#include <inttypes.h>
#include <stdbool.h>
#include <string.h>

#include "esp_log.h"
#include "esp_random.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/task.h"
#include "sdkconfig.h"

#include "board.h"
#include "logic.h"
#include "transport.h"

#define US_PER_MS INT64_C(1000)
#define STATE_MAX_AGE_US (CONFIG_MOSCO_STATE_MAX_AGE_MS * US_PER_MS)
#define PRESS_MAX_AGE_US (CONFIG_MOSCO_PRESS_MAX_AGE_MS * US_PER_MS)

typedef struct {
    mosco_window_gate_t gate;
    mosco_state_t state;
    uint32_t connection;
    bool connected;
} device_state_t;

static const char *TAG = "moscogame";
static portMUX_TYPE state_lock = portMUX_INITIALIZER_UNLOCKED;
static device_state_t device;
static QueueHandle_t press_queue;
static char boot_id[37];

static device_state_t read_device_state(void)
{
    portENTER_CRITICAL(&state_lock);
    const device_state_t copy = device;
    portEXIT_CRITICAL(&state_lock);
    return copy;
}

static void on_link(bool connected)
{
    portENTER_CRITICAL(&state_lock);
    if (connected != device.connected) {
        device.connected = connected;
        ++device.connection;
        device.gate.armed = false;
        ++device.gate.generation;
    }
    portEXIT_CRITICAL(&state_lock);
}

static void disarm(void)
{
    portENTER_CRITICAL(&state_lock);
    if (device.gate.armed) {
        device.gate.armed = false;
        ++device.gate.generation;
    }
    portEXIT_CRITICAL(&state_lock);
}

static void update_window(const mosco_http_result_t *result, uint32_t connection)
{
    const mosco_state_t *state = &result->state;
    const bool armed = state->armed && state->mode != MOSCO_MODE_IDLE &&
                       state->window[0] != '\0' && state->remaining_ms > 0;
    const int64_t expires_us = result->started_us + state->remaining_ms * US_PER_MS;
    portENTER_CRITICAL(&state_lock);
    if (device.connected && device.connection == connection) {
        if (armed != device.gate.armed || state->mode != device.state.mode ||
            strcmp(state->window, device.state.window) != 0 ||
            device.gate.expires_us <= result->started_us) {
            ++device.gate.generation;
            device.gate.changed_us = result->finished_us;
        }
        device.state = *state;
        device.gate.armed = armed;
        device.gate.observed_us = result->started_us;
        device.gate.expires_us = expires_us;
    }
    portEXIT_CRITICAL(&state_lock);
}

static void on_press(int64_t edge_us)
{
    static uint32_t sequence;
    static int64_t last_unavailable_us = -1000000;
    const device_state_t current = read_device_state();
    const int64_t now_us = esp_timer_get_time();
    mosco_press_t press;
    if (mosco_capture_press(&current.gate, current.connected, edge_us, now_us,
                            STATE_MAX_AGE_US, &sequence, &press) &&
        xQueueSend(press_queue, &press, 0) == pdTRUE) {
        return;
    }
    if (now_us - last_unavailable_us >= 250 * US_PER_MS) {
        mosco_board_signal(MOSCO_SIGNAL_UNAVAILABLE);
        last_unavailable_us = now_us;
    }
}

static void make_boot_id(void)
{
    const char digits[] = "0123456789abcdef";
    uint8_t bytes[16];
    esp_fill_random(bytes, sizeof(bytes));
    bytes[6] = (uint8_t)((bytes[6] & 0x0f) | 0x40);
    bytes[8] = (uint8_t)((bytes[8] & 0x3f) | 0x80);
    char *next = boot_id;
    for (size_t i = 0; i < sizeof(bytes); ++i) {
        if (i == 4 || i == 6 || i == 8 || i == 10) {
            *next++ = '-';
        }
        *next++ = digits[bytes[i] >> 4];
        *next++ = digits[bytes[i] & 0x0f];
    }
    *next = '\0';
}

static void send_press(const mosco_press_t *press)
{
    char request_id[MOSCO_REQUEST_ID_CAPACITY];
    mosco_request_id(request_id, boot_id, press->sequence);
    const device_state_t original = read_device_state();
    const char *outcome = "expired";
    mosco_signal_t signal = MOSCO_SIGNAL_UNAVAILABLE;
    unsigned int attempts = 0;
    int64_t first_send_us = -1;
    int64_t last_response_us = -1;

    while (true) {
        const device_state_t current = read_device_state();
        if (!mosco_can_transmit(&current.gate, press, current.connected, esp_timer_get_time(),
                                STATE_MAX_AGE_US, PRESS_MAX_AGE_US)) {
            break;
        }
        if (attempts == 0) {
            mosco_board_signal(MOSCO_SIGNAL_SENT);
        }

        const mosco_http_result_t result = mosco_transport_request(original.state.window,
                                                                  request_id);
        if (++attempts == 1) {
            first_send_us = result.started_us;
        }
        last_response_us = result.finished_us;

        if (result.error == ESP_OK && result.status == 200) {
            const bool won = original.state.mode == MOSCO_MODE_BUZZ && result.state.won;
            signal = won ? MOSCO_SIGNAL_WON : MOSCO_SIGNAL_CONFIRMED;
            outcome = won ? "won" : "confirmed";
            break;
        }
        if (result.status >= 400 && result.status < 500) {
            outcome = "refused";
            signal = MOSCO_SIGNAL_REFUSED;
        } else {
            outcome = "transport_error";
            signal = MOSCO_SIGNAL_UNAVAILABLE;
        }
        if (!mosco_can_retry(attempts, result.error != ESP_OK, result.status)) {
            break;
        }
        vTaskDelay(pdMS_TO_TICKS(40));
    }
    if (attempts > 0) {
        disarm();
    }
    mosco_board_signal(signal);
    ESP_LOGI(TAG, "MOSCO_TIMING,direct,%s,%s,%" PRId64 ",%" PRId64 ",%" PRId64 ",%u,%s",
             mosco_device_label(), request_id, press->edge_us, first_send_us,
             last_response_us, attempts, outcome);
}

static void network_task(void *unused)
{
    (void)unused;
    const esp_err_t started = mosco_transport_start(on_link);
    if (started != ESP_OK) {
        ESP_LOGE(TAG, "Network unavailable: %s", esp_err_to_name(started));
        vTaskDelete(NULL);
        return;
    }
    make_boot_id();
    int64_t next_poll_us = 0;
    uint32_t polled_connection = 0;
    while (true) {
        if (!mosco_transport_wait_ready()) {
            next_poll_us = 0;
            continue;
        }
        const device_state_t current = read_device_state();
        const int64_t now_us = esp_timer_get_time();
        if (now_us >= next_poll_us || current.connection != polled_connection) {
            const mosco_http_result_t result = mosco_transport_request(NULL, NULL);
            if (result.error == ESP_OK && result.status == 200) {
                update_window(&result, current.connection);
            } else {
                disarm();
                ESP_LOGW(TAG, "Device state unavailable: HTTP %d, %s", result.status,
                         esp_err_to_name(result.error));
            }
            polled_connection = current.connection;
            next_poll_us = result.finished_us + CONFIG_MOSCO_POLL_MS * US_PER_MS;
        }
        const int64_t remaining_us = next_poll_us - esp_timer_get_time();
        const TickType_t wait_ticks = remaining_us > 0
                                          ? pdMS_TO_TICKS((remaining_us + US_PER_MS - 1) / US_PER_MS)
                                          : 0;
        mosco_press_t press;
        if (xQueueReceive(press_queue, &press, wait_ticks) == pdTRUE) {
            send_press(&press);
            next_poll_us = 0;
        }
    }
}

void app_main(void)
{
    press_queue = xQueueCreate(4, sizeof(mosco_press_t));
    if (press_queue == NULL) {
        ESP_LOGE(TAG, "Could not allocate press queue");
        return;
    }
    const esp_err_t board = mosco_board_start(on_press);
    if (board != ESP_OK) {
        ESP_LOGE(TAG, "Could not initialize board: %s", esp_err_to_name(board));
        return;
    }
    if (xTaskCreate(network_task, "mosco_network", 9216, NULL, 4, NULL) != pdPASS) {
        ESP_LOGE(TAG, "Could not start network task");
    }
}

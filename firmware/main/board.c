#include "board.h"

#include <stdbool.h>

#include "driver/gpio.h"
#include "driver/ledc.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "freertos/task.h"
#include "sdkconfig.h"

#include "logic.h"

typedef struct {
    int64_t timestamp_us;
    bool pressed;
} gpio_edge_t;

typedef struct {
    unsigned int hz;
    uint16_t duration_ms;
    uint16_t gap_ms;
} tone_t;

static const tone_t signals[][4] = {
    [MOSCO_SIGNAL_UNAVAILABLE] = {{550, 170, 0}},
    [MOSCO_SIGNAL_SENT] = {{1250, 35, 0}},
    [MOSCO_SIGNAL_CONFIRMED] = {{1300, 55, 55}, {1800, 110, 0}},
    [MOSCO_SIGNAL_WON] = {{1500, 65, 45}, {2100, 65, 45}, {2600, 160, 0}},
    [MOSCO_SIGNAL_REFUSED] = {{950, 95, 55}, {550, 95, 0}},
};

static QueueHandle_t edge_queue;
static QueueHandle_t signal_queue;
static portMUX_TYPE edge_lock = portMUX_INITIALIZER_UNLOCKED;
static bool edge_queue_overflow;
static void (*press_handler)(int64_t);
static const char *TAG = "mosco_board";

static bool button_is_pressed(void)
{
#ifdef CONFIG_MOSCO_BUTTON_ACTIVE_LOW
    return gpio_get_level(CONFIG_MOSCO_BUTTON_GPIO) == 0;
#else
    return gpio_get_level(CONFIG_MOSCO_BUTTON_GPIO) != 0;
#endif
}

static void button_isr(void *unused)
{
    (void)unused;
    const gpio_edge_t edge = {
        .timestamp_us = esp_timer_get_time(),
        .pressed = button_is_pressed(),
    };
    BaseType_t wake = pdFALSE;
    if (xQueueSendFromISR(edge_queue, &edge, &wake) != pdTRUE) {
        portENTER_CRITICAL_ISR(&edge_lock);
        edge_queue_overflow = true;
        portEXIT_CRITICAL_ISR(&edge_lock);
    }
    if (wake == pdTRUE) {
        portYIELD_FROM_ISR();
    }
}

static bool take_edge_overflow(void)
{
    portENTER_CRITICAL(&edge_lock);
    const bool overflow = edge_queue_overflow;
    edge_queue_overflow = false;
    portEXIT_CRITICAL(&edge_lock);
    return overflow;
}

static void button_task(void *unused)
{
    (void)unused;
    const int64_t debounce_us = CONFIG_MOSCO_DEBOUNCE_MS * INT64_C(1000);
    mosco_button_t button;
    mosco_button_init(&button, button_is_pressed(), esp_timer_get_time(), debounce_us);
    while (true) {
        gpio_edge_t edge;
        const bool got_edge = xQueueReceive(edge_queue, &edge, 1) == pdTRUE;
        if (take_edge_overflow()) {
            xQueueReset(edge_queue);
            mosco_button_init(&button, button_is_pressed(), esp_timer_get_time(), debounce_us);
            ESP_LOGW(TAG, "GPIO edge queue full");
            continue;
        }
        if (!got_edge) {
            edge.timestamp_us = esp_timer_get_time();
            edge.pressed = button_is_pressed();
            if (edge.pressed != button.raw_pressed) {
                continue;
            }
        }
        int64_t edge_us;
        if (mosco_button_observe(&button, edge.pressed, edge.timestamp_us, &edge_us)) {
            press_handler(edge_us);
        }
    }
}

static int buzzer_active_level(void)
{
#ifdef CONFIG_MOSCO_BUZZER_ACTIVE_LOW
    return 0;
#else
    return 1;
#endif
}

static esp_err_t configure_buzzer(void)
{
#ifdef CONFIG_MOSCO_BUZZER_PASSIVE
    const ledc_timer_config_t timer = {
        .speed_mode = LEDC_LOW_SPEED_MODE,
        .duty_resolution = LEDC_TIMER_10_BIT,
        .timer_num = LEDC_TIMER_0,
        .freq_hz = 1300,
        .clk_cfg = LEDC_AUTO_CLK,
    };
    esp_err_t result = ledc_timer_config(&timer);
    if (result != ESP_OK) {
        return result;
    }
    const ledc_channel_config_t channel = {
        .gpio_num = CONFIG_MOSCO_BUZZER_GPIO,
        .speed_mode = LEDC_LOW_SPEED_MODE,
        .channel = LEDC_CHANNEL_0,
        .timer_sel = LEDC_TIMER_0,
        .flags.output_invert = buzzer_active_level() == 0,
    };
    return ledc_channel_config(&channel);
#else
    esp_err_t result = gpio_set_level(CONFIG_MOSCO_BUZZER_GPIO, !buzzer_active_level());
    if (result != ESP_OK) {
        return result;
    }
    const gpio_config_t output = {
        .pin_bit_mask = UINT64_C(1) << CONFIG_MOSCO_BUZZER_GPIO,
        .mode = GPIO_MODE_OUTPUT,
    };
    return gpio_config(&output);
#endif
}

static void play_tone(const tone_t *tone)
{
#ifdef CONFIG_MOSCO_BUZZER_PASSIVE
    if (ledc_set_freq(LEDC_LOW_SPEED_MODE, LEDC_TIMER_0, tone->hz) == 0) {
        return;
    }
    ledc_set_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0, 512);
    ledc_update_duty(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0);
#else
    gpio_set_level(CONFIG_MOSCO_BUZZER_GPIO, buzzer_active_level());
#endif
    vTaskDelay(pdMS_TO_TICKS(tone->duration_ms));
#ifdef CONFIG_MOSCO_BUZZER_PASSIVE
    ledc_stop(LEDC_LOW_SPEED_MODE, LEDC_CHANNEL_0, 0);
#else
    gpio_set_level(CONFIG_MOSCO_BUZZER_GPIO, !buzzer_active_level());
#endif
    if (tone->gap_ms > 0) {
        vTaskDelay(pdMS_TO_TICKS(tone->gap_ms));
    }
}

static void buzzer_task(void *unused)
{
    (void)unused;
    mosco_signal_t signal;
    while (true) {
        if (xQueueReceive(signal_queue, &signal, portMAX_DELAY) == pdTRUE) {
            for (const tone_t *tone = signals[signal]; tone->duration_ms > 0; ++tone) {
                play_tone(tone);
            }
        }
    }
}

esp_err_t mosco_board_start(void (*on_press)(int64_t edge_us))
{
    if (!GPIO_IS_VALID_GPIO(CONFIG_MOSCO_BUTTON_GPIO) ||
        !GPIO_IS_VALID_OUTPUT_GPIO(CONFIG_MOSCO_BUZZER_GPIO) ||
        CONFIG_MOSCO_BUTTON_GPIO == CONFIG_MOSCO_BUZZER_GPIO) {
        return ESP_ERR_INVALID_ARG;
    }
    esp_err_t result = configure_buzzer();
    if (result != ESP_OK) {
        return result;
    }
    gpio_config_t input = {
        .pin_bit_mask = UINT64_C(1) << CONFIG_MOSCO_BUTTON_GPIO,
        .mode = GPIO_MODE_INPUT,
        .intr_type = GPIO_INTR_ANYEDGE,
    };
#if defined(CONFIG_MOSCO_BUTTON_INTERNAL_PULL) && defined(CONFIG_MOSCO_BUTTON_ACTIVE_LOW)
    input.pull_up_en = GPIO_PULLUP_ENABLE;
#elif defined(CONFIG_MOSCO_BUTTON_INTERNAL_PULL)
    input.pull_down_en = GPIO_PULLDOWN_ENABLE;
#endif
    result = gpio_config(&input);
    if (result != ESP_OK) {
        return result;
    }
    edge_queue = xQueueCreate(32, sizeof(gpio_edge_t));
    signal_queue = xQueueCreate(16, sizeof(mosco_signal_t));
    if (edge_queue == NULL || signal_queue == NULL) {
        return ESP_ERR_NO_MEM;
    }
    press_handler = on_press;
    result = gpio_install_isr_service(0);
    if (result != ESP_OK) {
        return result;
    }
    result = gpio_isr_handler_add(CONFIG_MOSCO_BUTTON_GPIO, button_isr, NULL);
    if (result != ESP_OK) {
        return result;
    }
    if (xTaskCreate(button_task, "mosco_button", 3072, NULL, 7, NULL) != pdPASS ||
        xTaskCreate(buzzer_task, "mosco_buzzer", 2048, NULL, 4, NULL) != pdPASS) {
        return ESP_ERR_NO_MEM;
    }
    return ESP_OK;
}

void mosco_board_signal(mosco_signal_t signal)
{
    if (xQueueSend(signal_queue, &signal, 0) == pdTRUE) {
        return;
    }
    if (signal == MOSCO_SIGNAL_WON || signal == MOSCO_SIGNAL_CONFIRMED) {
        mosco_signal_t ignored;
        xQueueReceive(signal_queue, &ignored, 0);
        xQueueSendToFront(signal_queue, &signal, 0);
    }
}

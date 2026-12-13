#include "transport.h"

#include <ctype.h>
#include <limits.h>
#include <stdio.h>
#include <string.h>

#include "cJSON.h"
#include "esp_check.h"
#include "esp_crt_bundle.h"
#include "esp_event.h"
#include "esp_http_client.h"
#include "esp_log.h"
#include "esp_netif.h"
#include "esp_netif_sntp.h"
#include "esp_timer.h"
#include "esp_wifi.h"
#include "esp_wifi_default.h"
#include "freertos/FreeRTOS.h"
#include "freertos/event_groups.h"
#include "freertos/task.h"
#include "nvs.h"
#include "nvs_flash.h"
#include "sdkconfig.h"

static const char *TAG = "mosco_transport";
static const EventBits_t IP_READY = BIT0;

static char endpoint[256];
static char authorization[192];
static char device_label[33];
static char response[1024];
static size_t response_length;
static bool response_overflow;
static bool response_seen;
static bool sntp_started;
static bool time_ready;
static EventGroupHandle_t network_events;
static esp_http_client_handle_t client;
static void (*link_handler)(bool);

static bool label_is_valid(const char *label)
{
    return label[0] != '\0' &&
           label[strspn(label, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-")] == '\0';
}

static bool token_is_valid(const char *token)
{
    return token[0] != '\0' &&
           token[strspn(token, "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~+/=")] == '\0';
}

static bool url_is_valid(const char *url)
{
    if (strncmp(url, "https://", 8) != 0 || !isalnum((unsigned char)url[8]) ||
        strpbrk(url, "@?#\\") != NULL || url[strlen(url) - 1] == '/') {
        return false;
    }
    for (const unsigned char *ch = (const unsigned char *)url; *ch != '\0'; ++ch) {
        if (*ch <= ' ' || *ch > '~') {
            return false;
        }
    }
    return true;
}

static esp_err_t read_setting(nvs_handle_t config, const char *key, char *out, size_t size)
{
    const esp_err_t result = nvs_get_str(config, key, out, &size);
    if (result != ESP_OK) {
        ESP_LOGE(TAG, "Configuration key %s: %s", key, esp_err_to_name(result));
    }
    return result;
}

static esp_err_t load_settings(wifi_config_t *station)
{
    esp_err_t result = nvs_flash_init_partition("mosco_cfg");
    if (result != ESP_OK) {
        return result;
    }
    nvs_handle_t config;
    result = nvs_open_from_partition("mosco_cfg", "mosco", NVS_READONLY, &config);
    if (result != ESP_OK) {
        return result;
    }

    char ssid[33];
    char password[65];
    char base[220];
    char token[160];
    result = read_setting(config, "ssid", ssid, sizeof(ssid));
    if (result == ESP_OK) {
        result = read_setting(config, "wifi_pass", password, sizeof(password));
    }
    if (result == ESP_OK) {
        result = read_setting(config, "base_url", base, sizeof(base));
    }
    if (result == ESP_OK) {
        result = read_setting(config, "token", token, sizeof(token));
    }
    if (result == ESP_OK) {
        result = read_setting(config, "label", device_label, sizeof(device_label));
    }
    nvs_close(config);
    if (result != ESP_OK) {
        return result;
    }

    if (ssid[0] == '\0' || strlen(password) < 8 || !url_is_valid(base) ||
        !token_is_valid(token) || !label_is_valid(device_label)) {
        return ESP_ERR_INVALID_ARG;
    }
    memcpy(station->sta.ssid, ssid, strlen(ssid));
    memcpy(station->sta.password, password, strlen(password));
    station->sta.threshold.authmode = WIFI_AUTH_WPA2_PSK;
    snprintf(endpoint, sizeof(endpoint), "%s/api/device", base);
    snprintf(authorization, sizeof(authorization), "Bearer %s", token);
    return ESP_OK;
}

static void wifi_event(void *unused, esp_event_base_t base, int32_t event_id, void *data)
{
    (void)unused;
    (void)data;
    if (base == IP_EVENT && event_id == IP_EVENT_STA_GOT_IP) {
        link_handler(true);
        xEventGroupSetBits(network_events, IP_READY);
    } else if (base == WIFI_EVENT && event_id == WIFI_EVENT_STA_DISCONNECTED) {
        link_handler(false);
        xEventGroupClearBits(network_events, IP_READY);
    } else if (base == IP_EVENT && event_id == IP_EVENT_STA_LOST_IP &&
               (xEventGroupGetBits(network_events) & IP_READY) != 0) {
        link_handler(false);
        xEventGroupClearBits(network_events, IP_READY);
        esp_wifi_disconnect();
    }
}

static esp_err_t on_http_event(esp_http_client_event_t *event)
{
    if (event->event_id == HTTP_EVENT_ON_HEADER || event->event_id == HTTP_EVENT_ON_FINISH) {
        response_seen = true;
    }
    if (event->event_id == HTTP_EVENT_ON_DATA) {
        const size_t size = (size_t)event->data_len;
        if (size >= sizeof(response) - response_length) {
            response_overflow = true;
        } else if (size > 0 && !response_overflow) {
            memcpy(response + response_length, event->data, size);
            response_length += size;
            response[response_length] = '\0';
        }
    }
    return ESP_OK;
}

esp_err_t mosco_transport_start(void (*on_link)(bool connected))
{
    link_handler = on_link;
    wifi_config_t station = {0};
    esp_err_t result = load_settings(&station);
    if (result != ESP_OK) {
        return result;
    }
    result = nvs_flash_init();
    if (result != ESP_OK) {
        return result;
    }
    network_events = xEventGroupCreate();
    if (network_events == NULL) {
        return ESP_ERR_NO_MEM;
    }

    ESP_RETURN_ON_ERROR(esp_netif_init(), TAG, "Network initialization");
    ESP_RETURN_ON_ERROR(esp_event_loop_create_default(), TAG, "Event loop");
    if (esp_netif_create_default_wifi_sta() == NULL) {
        return ESP_FAIL;
    }
    wifi_init_config_t wifi = WIFI_INIT_CONFIG_DEFAULT();
    ESP_RETURN_ON_ERROR(esp_wifi_init(&wifi), TAG, "Wi-Fi initialization");
    ESP_RETURN_ON_ERROR(esp_event_handler_register(WIFI_EVENT, WIFI_EVENT_STA_DISCONNECTED,
                                                   wifi_event, NULL), TAG, "Wi-Fi event");
    ESP_RETURN_ON_ERROR(esp_event_handler_register(IP_EVENT, IP_EVENT_STA_GOT_IP,
                                                   wifi_event, NULL), TAG, "IP event");
    ESP_RETURN_ON_ERROR(esp_event_handler_register(IP_EVENT, IP_EVENT_STA_LOST_IP,
                                                   wifi_event, NULL), TAG, "IP lost event");
    ESP_RETURN_ON_ERROR(esp_wifi_set_storage(WIFI_STORAGE_RAM), TAG, "Wi-Fi storage");
    ESP_RETURN_ON_ERROR(esp_wifi_set_mode(WIFI_MODE_STA), TAG, "Wi-Fi mode");
    ESP_RETURN_ON_ERROR(esp_wifi_set_config(WIFI_IF_STA, &station), TAG, "Wi-Fi configuration");
    ESP_RETURN_ON_ERROR(esp_wifi_start(), TAG, "Wi-Fi start");
    ESP_RETURN_ON_ERROR(esp_wifi_set_ps(WIFI_PS_NONE), TAG, "Wi-Fi power saving");

    esp_sntp_config_t time_config = ESP_NETIF_SNTP_DEFAULT_CONFIG(CONFIG_MOSCO_NTP_SERVER);
    time_config.start = false;
    ESP_RETURN_ON_ERROR(esp_netif_sntp_init(&time_config), TAG, "SNTP initialization");

#ifdef MOSCO_PRIVATE_CA
    extern const char mosco_ca[] asm("_binary_mosco_ca_pem_start");
#endif
    const esp_http_client_config_t http = {
        .url = endpoint,
        .transport_type = HTTP_TRANSPORT_OVER_SSL,
        .event_handler = on_http_event,
#ifdef MOSCO_PRIVATE_CA
        .cert_pem = mosco_ca,
#else
        .crt_bundle_attach = esp_crt_bundle_attach,
#endif
        .timeout_ms = CONFIG_MOSCO_HTTP_TIMEOUT_MS,
        .disable_auto_redirect = true,
        .max_authorization_retries = -1,
        .keep_alive_enable = true,
    };
    client = esp_http_client_init(&http);
    if (client == NULL) {
        return ESP_ERR_NO_MEM;
    }
    ESP_RETURN_ON_ERROR(esp_http_client_set_header(client, "Authorization", authorization),
                        TAG, "Authorization header");
    return esp_http_client_set_header(client, "Cache-Control", "no-cache");
}

bool mosco_transport_wait_ready(void)
{
    if ((xEventGroupGetBits(network_events) & IP_READY) == 0) {
        esp_http_client_close(client);
        esp_wifi_connect();
        const EventBits_t ready = xEventGroupWaitBits(network_events, IP_READY, pdFALSE,
                                                      pdTRUE, pdMS_TO_TICKS(3000));
        if ((ready & IP_READY) == 0) {
            return false;
        }
    }
    if (!sntp_started) {
        sntp_started = esp_netif_sntp_start() == ESP_OK;
        if (!sntp_started) {
            vTaskDelay(pdMS_TO_TICKS(1000));
            return false;
        }
    }
    if (!time_ready) {
        time_ready = esp_netif_sntp_sync_wait(pdMS_TO_TICKS(3000)) == ESP_OK;
    }
    return time_ready && (xEventGroupGetBits(network_events) & IP_READY) != 0;
}

const char *mosco_device_label(void)
{
    return device_label;
}

static bool parse_state(mosco_state_t *out)
{
    cJSON *root = cJSON_ParseWithLengthOpts(response, response_length + 1, NULL, true);
    if (!cJSON_IsObject(root)) {
        cJSON_Delete(root);
        return false;
    }
    const cJSON *window = cJSON_GetObjectItemCaseSensitive(root, "window");
    const cJSON *mode = cJSON_GetObjectItemCaseSensitive(root, "mode");
    const cJSON *remaining = cJSON_GetObjectItemCaseSensitive(root, "remainingMs");
    const cJSON *armed = cJSON_GetObjectItemCaseSensitive(root, "armed");
    const cJSON *won = cJSON_GetObjectItemCaseSensitive(root, "won");
    bool valid = cJSON_IsString(window) && strlen(window->valuestring) <= MOSCO_WINDOW_MAX &&
                 cJSON_IsString(mode) && cJSON_IsNumber(remaining) &&
                 remaining->valuedouble >= 0 && remaining->valuedouble <= INT_MAX &&
                 remaining->valuedouble == remaining->valueint &&
                 cJSON_IsBool(armed) && cJSON_IsBool(won);
    if (valid) {
        strcpy(out->window, window->valuestring);
        out->armed = cJSON_IsTrue(armed);
        out->won = cJSON_IsTrue(won);
        out->remaining_ms = remaining->valueint;
        if (strcmp(mode->valuestring, "buzz") == 0) {
            out->mode = MOSCO_MODE_BUZZ;
        } else if (strcmp(mode->valuestring, "timer") == 0) {
            out->mode = MOSCO_MODE_TIMER;
        } else if (strcmp(mode->valuestring, "response") == 0) {
            out->mode = MOSCO_MODE_RESPONSE;
        } else {
            out->mode = MOSCO_MODE_IDLE;
            valid = strcmp(mode->valuestring, "idle") == 0;
        }
    }
    cJSON_Delete(root);
    return valid;
}

mosco_http_result_t mosco_transport_request(const char *window, const char *request_id)
{
    mosco_http_result_t result = {
        .error = ESP_ERR_NO_MEM,
        .started_us = esp_timer_get_time(),
    };
    char *payload = NULL;
    if (request_id != NULL) {
        cJSON *body = cJSON_CreateObject();
        if (body != NULL && cJSON_AddStringToObject(body, "window", window) != NULL &&
            cJSON_AddStringToObject(body, "requestId", request_id) != NULL) {
            payload = cJSON_PrintUnformatted(body);
        }
        cJSON_Delete(body);
        if (payload == NULL) {
            result.finished_us = esp_timer_get_time();
            return result;
        }
    }

    response[0] = '\0';
    response_length = 0;
    response_overflow = false;
    response_seen = false;
    result.error = ESP_OK;
    if (payload != NULL) {
        result.error = esp_http_client_set_header(client, "Content-Type", "application/json");
        if (result.error == ESP_OK) {
            result.error = esp_http_client_set_post_field(client, payload, (int)strlen(payload));
        }
    }
    if (result.error == ESP_OK) {
        result.error = esp_http_client_set_method(client, payload != NULL ? HTTP_METHOD_POST
                                                                         : HTTP_METHOD_GET);
    }
    if (result.error == ESP_OK) {
        result.started_us = esp_timer_get_time();
        result.error = esp_http_client_perform(client);
        if (response_seen) {
            result.status = esp_http_client_get_status_code(client);
        }
    }
    result.finished_us = esp_timer_get_time();
    if (payload != NULL) {
        esp_http_client_set_post_field(client, NULL, 0);
        cJSON_free(payload);
    }

    if (result.error != ESP_OK || !esp_http_client_is_complete_data_received(client)) {
        esp_http_client_close(client);
        if (result.error == ESP_OK) {
            result.error = ESP_ERR_INVALID_RESPONSE;
        }
    } else if (result.status == 200 && (response_overflow || !parse_state(&result.state))) {
        result.error = ESP_ERR_INVALID_RESPONSE;
    }
    return result;
}

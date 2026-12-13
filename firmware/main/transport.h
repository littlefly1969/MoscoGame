#ifndef MOSCO_TRANSPORT_H
#define MOSCO_TRANSPORT_H

#include <stdbool.h>
#include <stdint.h>

#include "esp_err.h"

#define MOSCO_WINDOW_MAX 64

typedef enum {
    MOSCO_MODE_IDLE,
    MOSCO_MODE_BUZZ,
    MOSCO_MODE_TIMER,
    MOSCO_MODE_RESPONSE,
} mosco_mode_t;

typedef struct {
    char window[MOSCO_WINDOW_MAX + 1];
    mosco_mode_t mode;
    int remaining_ms;
    bool armed;
    bool won;
} mosco_state_t;

typedef struct {
    esp_err_t error;
    int status;
    mosco_state_t state;
    int64_t started_us;
    int64_t finished_us;
} mosco_http_result_t;

esp_err_t mosco_transport_start(void (*on_link)(bool connected));
bool mosco_transport_wait_ready(void);
const char *mosco_device_label(void);
mosco_http_result_t mosco_transport_request(const char *window, const char *request_id);

#endif

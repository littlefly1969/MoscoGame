#ifndef MOSCO_LOGIC_H
#define MOSCO_LOGIC_H

#include <stdbool.h>
#include <stdint.h>

#define MOSCO_REQUEST_ID_CAPACITY 48

typedef struct {
    bool stable_pressed;
    bool raw_pressed;
    int64_t raw_since_us;
    int64_t debounce_us;
} mosco_button_t;

typedef struct {
    uint32_t generation;
    int64_t changed_us;
    int64_t observed_us;
    int64_t expires_us;
    bool armed;
} mosco_window_gate_t;

typedef struct {
    int64_t edge_us;
    uint32_t generation;
    uint32_t sequence;
} mosco_press_t;

void mosco_button_init(mosco_button_t *button, bool pressed, int64_t now_us,
                       int64_t debounce_us);
bool mosco_button_observe(mosco_button_t *button, bool pressed, int64_t now_us,
                          int64_t *edge_us);
bool mosco_capture_press(const mosco_window_gate_t *gate, bool connected,
                         int64_t edge_us, int64_t now_us, int64_t state_max_age_us,
                         uint32_t *sequence, mosco_press_t *press);
bool mosco_can_transmit(const mosco_window_gate_t *gate, const mosco_press_t *press,
                        bool connected, int64_t now_us, int64_t state_max_age_us,
                        int64_t press_max_age_us);
bool mosco_can_retry(unsigned int attempts, bool transport_error, int http_status);
void mosco_request_id(char out[MOSCO_REQUEST_ID_CAPACITY], const char *boot_id,
                      uint32_t sequence);

#endif

#include "logic.h"

#include <inttypes.h>
#include <stdio.h>

void mosco_button_init(mosco_button_t *button, bool pressed, int64_t now_us,
                       int64_t debounce_us)
{
    *button = (mosco_button_t){
        .stable_pressed = pressed,
        .raw_pressed = pressed,
        .raw_since_us = now_us,
        .debounce_us = debounce_us,
    };
}

bool mosco_button_observe(mosco_button_t *button, bool pressed, int64_t now_us,
                          int64_t *edge_us)
{
    if (now_us < button->raw_since_us) {
        return false;
    }

    bool new_press = false;
    if (button->raw_pressed != button->stable_pressed &&
        now_us - button->raw_since_us >= button->debounce_us) {
        button->stable_pressed = button->raw_pressed;
        if (button->stable_pressed) {
            *edge_us = button->raw_since_us;
            new_press = true;
        }
    }

    if (button->raw_pressed != pressed) {
        button->raw_pressed = pressed;
        button->raw_since_us = now_us;
    }
    return new_press;
}

static bool window_is_fresh(const mosco_window_gate_t *gate, bool connected,
                            int64_t now_us, int64_t state_max_age_us)
{
    return connected && gate->armed && now_us >= gate->observed_us &&
           now_us < gate->expires_us &&
           now_us - gate->observed_us <= state_max_age_us;
}

bool mosco_capture_press(const mosco_window_gate_t *gate, bool connected,
                         int64_t edge_us, int64_t now_us, int64_t state_max_age_us,
                         uint32_t *sequence, mosco_press_t *press)
{
    if (!window_is_fresh(gate, connected, now_us, state_max_age_us) ||
        edge_us < gate->changed_us || edge_us > now_us || *sequence == UINT32_MAX) {
        return false;
    }

    *press = (mosco_press_t){
        .edge_us = edge_us,
        .generation = gate->generation,
        .sequence = ++*sequence,
    };
    return true;
}

bool mosco_can_transmit(const mosco_window_gate_t *gate, const mosco_press_t *press,
                        bool connected, int64_t now_us, int64_t state_max_age_us,
                        int64_t press_max_age_us)
{
    return window_is_fresh(gate, connected, now_us, state_max_age_us) &&
           press->generation == gate->generation && now_us >= press->edge_us &&
           now_us - press->edge_us <= press_max_age_us;
}

bool mosco_can_retry(unsigned int attempts, bool transport_error, int http_status)
{
    if (attempts != 1) {
        return false;
    }
    if (http_status >= 400 && http_status < 500) {
        return http_status == 408 || http_status == 429;
    }
    return transport_error || (http_status >= 500 && http_status < 600);
}

void mosco_request_id(char out[MOSCO_REQUEST_ID_CAPACITY], const char *boot_id,
                      uint32_t sequence)
{
    snprintf(out, MOSCO_REQUEST_ID_CAPACITY, "%s-%" PRIu32, boot_id, sequence);
}

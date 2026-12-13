#ifndef MOSCO_BOARD_H
#define MOSCO_BOARD_H

#include <stdint.h>

#include "esp_err.h"

typedef enum {
    MOSCO_SIGNAL_UNAVAILABLE,
    MOSCO_SIGNAL_SENT,
    MOSCO_SIGNAL_CONFIRMED,
    MOSCO_SIGNAL_WON,
    MOSCO_SIGNAL_REFUSED,
} mosco_signal_t;

esp_err_t mosco_board_start(void (*on_press)(int64_t edge_us));
void mosco_board_signal(mosco_signal_t signal);

#endif

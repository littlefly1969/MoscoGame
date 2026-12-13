#include "logic.h"

#include <assert.h>
#include <stdio.h>
#include <string.h>

static void check_debounce(void)
{
    mosco_button_t button;
    int64_t edge_us;
    mosco_button_init(&button, false, 0, 20000);
    assert(!mosco_button_observe(&button, true, 500, &edge_us));
    assert(!mosco_button_observe(&button, false, 1800, &edge_us));
    assert(!mosco_button_observe(&button, true, 3400, &edge_us));
    assert(!mosco_button_observe(&button, true, 23399, &edge_us));
    assert(mosco_button_observe(&button, true, 23400, &edge_us));
    assert(edge_us == 3400);
    assert(!mosco_button_observe(&button, true, 90000, &edge_us));
    assert(!mosco_button_observe(&button, false, 100000, &edge_us));
    assert(!mosco_button_observe(&button, true, 101000, &edge_us));
    assert(!mosco_button_observe(&button, true, 125000, &edge_us));
    assert(!mosco_button_observe(&button, false, 130000, &edge_us));
    assert(!mosco_button_observe(&button, true, 155000, &edge_us));
    assert(!mosco_button_observe(&button, false, 140000, &edge_us));
    assert(mosco_button_observe(&button, false, 175000, &edge_us));
    assert(edge_us == 155000);

    mosco_button_init(&button, true, 0, 20000);
    assert(!mosco_button_observe(&button, true, 50000, &edge_us));
    assert(!mosco_button_observe(&button, false, 60000, &edge_us));
    assert(!mosco_button_observe(&button, true, 85000, &edge_us));
    assert(mosco_button_observe(&button, true, 110000, &edge_us));
    assert(edge_us == 85000);
}

static void check_timing_and_replay(void)
{
    mosco_window_gate_t gate = {
        .changed_us = 100000,
        .observed_us = 90000,
        .expires_us = 550000,
        .generation = 3,
        .armed = true,
    };
    uint32_t sequence = 0;
    mosco_press_t press;
    assert(!mosco_capture_press(&gate, false, 101000, 121000, 400000, &sequence, &press));
    assert(!mosco_capture_press(&gate, true, 99000, 119000, 400000, &sequence, &press));
    assert(!mosco_capture_press(&gate, true, 122000, 121000, 400000, &sequence, &press));
    assert(mosco_capture_press(&gate, true, 101000, 121000, 400000, &sequence, &press));
    assert(press.edge_us == 101000 && press.sequence == 1 && press.generation == 3);
    assert(mosco_can_transmit(&gate, &press, true, 251000, 400000, 150000));
    assert(!mosco_can_transmit(&gate, &press, true, 251001, 400000, 150000));
    assert(!mosco_can_transmit(&gate, &press, false, 250000, 400000, 150000));
    assert(!mosco_can_transmit(&gate, &press, true, 490001, 400000, 500000));
    assert(!mosco_can_transmit(&gate, &press, true, 550000, 800000, 500000));
    ++gate.generation;
    assert(!mosco_can_transmit(&gate, &press, true, 249000, 400000, 150000));
    gate.armed = false;
    assert(!mosco_capture_press(&gate, true, 249000, 270000, 400000, &sequence, &press));
    gate.armed = true;
    gate.changed_us = 250000;
    assert(mosco_capture_press(&gate, true, 251000, 271000, 400000, &sequence, &press));
    assert(press.sequence == 2 && press.generation == 4);
    sequence = UINT32_MAX;
    assert(!mosco_capture_press(&gate, true, 251000, 271000, 400000, &sequence, &press));

    assert(mosco_can_retry(1, true, 0));
    assert(mosco_can_retry(1, false, 408));
    assert(mosco_can_retry(1, false, 429));
    assert(mosco_can_retry(1, false, 503));
    assert(!mosco_can_retry(1, false, 200));
    assert(!mosco_can_retry(1, false, 403));
    assert(!mosco_can_retry(1, false, 409));
    assert(!mosco_can_retry(1, true, 401));
    assert(!mosco_can_retry(2, true, 503));

    char original[MOSCO_REQUEST_ID_CAPACITY];
    char retry[MOSCO_REQUEST_ID_CAPACITY];
    const char *boot_id = "4560577d-bd1f-479b-83c7-88c81ac0fae1";
    mosco_request_id(original, boot_id, press.sequence);
    mosco_request_id(retry, boot_id, press.sequence);
    assert(strcmp(original, retry) == 0);
    mosco_request_id(retry, boot_id, press.sequence + 1);
    assert(strcmp(original, retry) != 0);
    mosco_request_id(retry, "19e05179-3704-4aeb-97ed-faae3485bbcc", press.sequence);
    assert(strcmp(original, retry) != 0);
    mosco_request_id(retry, boot_id, UINT32_MAX);
    assert(strlen(retry) == MOSCO_REQUEST_ID_CAPACITY - 1);
}

int main(void)
{
    check_debounce();
    check_timing_and_replay();
    puts("OK: debounce, timing, request identity and retry");
    return 0;
}

idf_component_register(
    SRCS "main.c" "board.c" "logic.c" "transport.c"
    INCLUDE_DIRS "."
    PRIV_REQUIRES esp_driver_gpio esp_driver_ledc esp_event esp_http_client
                  esp_hw_support esp_netif esp_timer esp_wifi json mbedtls nvs_flash
)

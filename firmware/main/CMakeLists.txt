idf_component_register(
    SRCS "main.c" "board.c" "logic.c" "transport.c"
    INCLUDE_DIRS "."
    PRIV_REQUIRES esp_driver_gpio esp_driver_ledc esp_event esp_http_client
                  esp_hw_support esp_netif esp_timer esp_wifi json mbedtls nvs_flash
)

# Private LAN builds may pin a dedicated issuing CA in place of the public bundle.
if(MOSCO_PRIVATE_CA)
    if(NOT EXISTS "${CMAKE_CURRENT_LIST_DIR}/mosco_ca.pem")
        message(FATAL_ERROR "MOSCO_PRIVATE_CA requires firmware/main/mosco_ca.pem")
    endif()
    target_add_binary_data(${COMPONENT_LIB} "mosco_ca.pem" TEXT)
    target_compile_definitions(${COMPONENT_LIB} PRIVATE MOSCO_PRIVATE_CA=1)
endif()

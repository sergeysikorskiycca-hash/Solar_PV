# UDP discovery

Реализация: `src/Network/Discovery/DiscoveryService.h/.cpp`. UDP 8766 принимает `SPP_DISCOVER/1\n` и возвращает JSON: service, device_id, model, tcp_port, firmware, protocol, wifi_mode.

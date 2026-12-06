#include "DiscoveryService.h"
#include <ArduinoJson.h>
#include <string.h>
bool DiscoveryService::begin(uint16_t port){return _udp.begin(port)==1;}
void DiscoveryService::poll(const char* deviceId,const char* model,const char* firmware,uint16_t tcpPort,const char* wifiMode){
  const int packet=_udp.parsePacket();if(packet<=0)return;
  char request[64];const int count=_udp.read(request,sizeof(request)-1);if(count<0)return;request[count]='\0';
  if(strcmp(request,"SPP_DISCOVER/1\n")&&strcmp(request,"SPP_DISCOVER/1"))return;
  StaticJsonDocument<384> ad;
  ad["service"]="solar-power-plant";ad["device_id"]=deviceId;ad["model"]=model;
  ad["tcp_port"]=tcpPort;ad["firmware"]=firmware;ad["protocol"]=1;ad["wifi_mode"]=wifiMode;
  String response;serializeJson(ad,response);
  _udp.beginPacket(_udp.remoteIP(),_udp.remotePort());
  _udp.write((const uint8_t*)response.c_str(),response.length());_udp.endPacket();
}

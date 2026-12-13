#include "AccessPointService.h"
#include <ESP8266WiFi.h>
#include <string.h>
#include "../../Core/DeviceIdentity.h"
bool AccessPointService::begin(const char* password,const String& suffix){
  if(!password||strlen(password)<8)return false;
  WiFi.mode(WIFI_AP);
  const String ssid=String("SolarPowerPlant-")+suffix;
  return WiFi.softAP(ssid.c_str(), password, 1, false, SPP_WIFI_MAX_CLIENTS);
}
String AccessPointService::ipAddress()const{return WiFi.softAPIP().toString();}

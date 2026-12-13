#include "RouterService.h"
#include <ESP8266WiFi.h>
bool RouterService::begin(const char* ssid,const char* password){
  if(!ssid||!ssid[0])return false;
  WiFi.mode(WIFI_STA);WiFi.begin(ssid,password?password:"");return true;
}
void RouterService::poll(){
  if(WiFi.status()==WL_CONNECTED||millis()-_lastReconnectAttempt<10000)return;
  _lastReconnectAttempt=millis();WiFi.reconnect();
}
bool RouterService::isConnected()const{return WiFi.status()==WL_CONNECTED;}
String RouterService::ipAddress()const{return WiFi.localIP().toString();}

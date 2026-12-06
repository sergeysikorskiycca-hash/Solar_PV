#include <Arduino.h>
#include <ESP8266WiFi.h>
#include <ArduinoJson.h>
#include "App.h"
#include "Core/DeviceIdentity.h"
#include "Drivers/DS3231/Ds3231Rtc.h"
#include "Communication/Protocol/ProtocolV1.h"
#include "Communication/USB/UsbSerialService.h"
#include "Network/AccessPoint/AccessPointService.h"
#include "Network/Router/RouterService.h"
#include "Network/Discovery/DiscoveryService.h"
#include "Network/TcpServer/TcpServerService.h"

#if __has_include("../config.h")
#include "../config.h"
#else
#error "Copy Configuration/config.example.h to Firmware/ESP8266/config.h before compiling"
#endif
#ifndef SPP_AP_PASSWORD
#error "Create Firmware/ESP8266/config.h from Configuration/config.example.h and set a unique AP password"
#endif
#ifndef SPP_WIFI_MODE
#define SPP_WIFI_MODE "AP"
#endif
#ifndef SPP_WIFI_SSID
#define SPP_WIFI_SSID ""
#endif
#ifndef SPP_WIFI_PASSWORD
#define SPP_WIFI_PASSWORD ""
#endif

namespace {
enum class InputTransport { Usb, Tcp };
Ds3231Rtc rtc;
UsbSerialService usb;
AccessPointService accessPoint;
RouterService router;
DiscoveryService discovery;
TcpServerService tcp(SPP_TCP_PORT);
String deviceId;
uint32_t sequenceNumber=0,lastTimeFrame=0,lastStatusFrame=0;
bool networkStarted=false;

String wifiMode(){return String(SPP_WIFI_MODE);}
String currentIp(){return wifiMode()=="AP"?accessPoint.ipAddress():router.ipAddress();}
String timestampUtc(bool& valid){
  String value;valid=false;
  if(!rtc.readUtc(value,valid)||!valid)return SPP_RTC_INVALID_TIMESTAMP;
  return value;
}
String createFrame(const char* type,JsonVariantConst payload,const String& timestamp){
  return ProtocolV1::encode(type,deviceId.c_str(),sequenceNumber++,timestamp,payload);
}
void transmit(const String& frame,InputTransport target,bool broadcast){
  if(frame.length()==0)return;
  if(broadcast||target==InputTransport::Usb)usb.send(frame);
  if(broadcast||target==InputTransport::Tcp)tcp.send(frame);
}
void sendIdentification(InputTransport target){
  StaticJsonDocument<384> payload;
  payload["protocol_version"]=SPP_PROTOCOL_VERSION;
  payload["model"]=SPP_DEVICE_MODEL;
  payload["firmware_version"]=SPP_FIRMWARE_VERSION;
  JsonArray caps=payload.createNestedArray("capabilities");
  caps.add("rtc_ds3231");caps.add("usb_serial");caps.add("wifi_ap");
  caps.add("wifi_sta");caps.add("udp_discovery");caps.add("tcp");
  bool valid=false;const String stamp=timestampUtc(valid);
  transmit(createFrame("IDENTIFICATION_RESPONSE",payload.as<JsonVariantConst>(),stamp),target,false);
}
void handleIncoming(const String& line,InputTransport source){
  StaticJsonDocument<768> decoded;String type;
  if(!ProtocolV1::decode(line,decoded,type))return;
  if(type=="IDENTIFY")sendIdentification(source);
  // No state-changing request is accepted until HMAC pairing is implemented.
}
void sendTime(){
  String reading;bool qualityValid=false;
  const bool readable=rtc.readUtc(reading,qualityValid);
  const String stamp=readable&&qualityValid?reading:SPP_RTC_INVALID_TIMESTAMP;
  StaticJsonDocument<256> payload;
  payload["source"]="DS3231";payload["quality"]=readable&&qualityValid?"valid":"invalid";
  if(readable){
    payload["rtc_reading_utc"]=reading;
    if(qualityValid)payload["rtc_utc"]=reading;
  }
  transmit(createFrame("TIME",payload.as<JsonVariantConst>(),stamp),InputTransport::Usb,true);
}
void sendStatus(){
  bool valid=false;const String stamp=timestampUtc(valid);
  StaticJsonDocument<384> payload;
  payload["uptime_seconds"]=millis()/1000;
  payload["wifi_mode"]=wifiMode();
  const bool connected=wifiMode()=="AP"||router.isConnected();
  payload["wifi_state"]=connected?"connected":"disconnected";
  payload["rtc_state"]=rtc.isAvailable()?(valid?"valid":"unverified"):"unavailable";
  payload.createNestedArray("sensor_states");
  payload["ip"]=currentIp();
  transmit(createFrame("DEVICE_STATUS",payload.as<JsonVariantConst>(),stamp),InputTransport::Usb,true);
}
void pollNetwork(){
  if(wifiMode()=="STA")router.poll();
  discovery.poll(deviceId.c_str(),SPP_DEVICE_MODEL,SPP_FIRMWARE_VERSION,SPP_TCP_PORT,SPP_WIFI_MODE);
  tcp.poll([](const String& line){handleIncoming(line,InputTransport::Tcp);});
}
void pollUsb(){usb.poll([](const String& line){handleIncoming(line,InputTransport::Usb);});}
}

void appSetup(){
  usb.begin(SPP_USB_BAUD_RATE);
  deviceId=String("spp-")+String(ESP.getChipId(),HEX);
  rtc.begin();
  WiFi.persistent(false);
  WiFi.setAutoReconnect(true);

  if(wifiMode()=="AP"){
    networkStarted=accessPoint.begin(SPP_AP_PASSWORD,String(ESP.getChipId(),HEX));
  }else if(wifiMode()=="STA"){
    networkStarted=router.begin(SPP_WIFI_SSID,SPP_WIFI_PASSWORD);
  }
  if(networkStarted){
    discovery.begin(SPP_UDP_DISCOVERY_PORT);
    tcp.begin();
  }
}

void appLoop(){
  pollUsb();
  if(networkStarted)pollNetwork();
  const uint32_t now=millis();
  if(now-lastTimeFrame>=1000){lastTimeFrame=now;sendTime();}
  if(now-lastStatusFrame>=5000){lastStatusFrame=now;sendStatus();}
  yield();
}

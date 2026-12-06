#include <Arduino.h>
#include <Wire.h>
#include <ESP8266WiFi.h>
#include <WiFiUdp.h>
#include <WiFiServer.h>
#include <ArduinoJson.h>
#include "App.h"
#if __has_include("config.h")
#include "config.h"
#endif

#ifndef SPP_AP_PASSWORD
#error "Create config.h from Configuration/config.example.h and set SPP_AP_PASSWORD"
#endif
#ifndef SPP_WIFI_SSID
#define SPP_WIFI_SSID ""
#endif
#ifndef SPP_WIFI_PASSWORD
#define SPP_WIFI_PASSWORD ""
#endif
#ifndef SPP_WIFI_MODE
#define SPP_WIFI_MODE "AP"
#endif

static const uint16_t UDP_PORT=8766, TCP_PORT=8765;
static const char* MODEL="Wemos D1 mini";
static const char* FW_VERSION="0.1.0";
static WiFiUDP udp;
static WiFiServer tcp(TCP_PORT);
static WiFiClient client;
static uint64_t seqNo=0;
static uint32_t lastTime=0, lastStatus=0, lastReconnect=0;
static bool rtcPresent=false;
static String deviceId;

static uint8_t bcd(uint8_t v){return (v/10)*16+(v%10);}
static uint8_t unbcd(uint8_t v){return (v>>4)*10+(v&15);}
static bool readRtc(String &iso){
  Wire.beginTransmission(0x68); Wire.write((uint8_t)0); if(Wire.endTransmission(false)!=0)return false;
  if(Wire.requestFrom(0x68,(uint8_t)7)!=7)return false;
  uint8_t s=unbcd(Wire.read()&0x7f), m=unbcd(Wire.read()&0x7f), h=unbcd(Wire.read()&0x3f);
  uint8_t d=unbcd(Wire.read()&0x3f); Wire.read(); uint8_t mo=unbcd(Wire.read()&0x1f); uint16_t y=2000+unbcd(Wire.read());
  if(mo<1||mo>12||d<1||d>31||h>23||m>59||s>59)return false;
  Wire.beginTransmission(0x68); Wire.write((uint8_t)0x0f); if(Wire.endTransmission(false)!=0)return false;
  if(Wire.requestFrom(0x68,(uint8_t)1)!=1)return false; uint8_t status=Wire.read(); if(status&0x80)return false;
  char out[40]; snprintf(out,sizeof(out),"%04u-%02u-%02uT%02u:%02u:%02u.0000000Z",y,mo,d,h,m,s); iso=out; return true;
}
static uint32_t crc32(const uint8_t* p,size_t n){
  uint32_t c=0xFFFFFFFF; while(n--){c^=*p++; for(uint8_t i=0;i<8;i++)c=(c&1)?(c>>1)^0xEDB88320UL:c>>1;} return c^0xFFFFFFFFUL;
}
template <typename TDocument>
static String frame(const char* type, TDocument& payload, bool useRtc){
  String ts="1970-01-01T00:00:00Z"; String rtc;
  if(useRtc && readRtc(rtc)) ts=rtc;
  DynamicJsonDocument d(1536); d["v"]=1; d["type"]=type; d["id"]=String(seqNo); d["seq"]=seqNo++;
  d["device"]=deviceId; d["timestamp"]=ts; d["payload"]=payload;
  String base; serializeJson(d,base); uint32_t crc=crc32((const uint8_t*)base.c_str(),base.length());
  base.remove(base.length()-1); base += ",\"crc32\":" + String(crc) + "}\n"; return base;
}
template <typename TDocument>
static bool sendFrame(const char* type, TDocument& p, bool useRtc=true){
  String s=frame(type,p,useRtc); if(s.length()>2048)return false;
  if(client && client.connected()) client.print(s);
  Serial.print(s); return true;
}
static void sendIdentify(){
  StaticJsonDocument<256> p; p["protocol_version"]=1; p["model"]=MODEL; p["firmware_version"]=FW_VERSION;
  JsonArray caps=p.createNestedArray("capabilities"); caps.add("rtc_ds3231"); caps.add("usb_serial"); caps.add("wifi_ap"); caps.add("wifi_sta"); caps.add("udp_discovery"); caps.add("tcp");
  sendFrame("IDENTIFICATION_RESPONSE",p,true);
}
static void handleLine(String line){
  line.trim();
  if(!line.length() || line.length()+1>2048) return;
  const int marker=line.indexOf(",\\"crc32\\":");
  if(marker<=0 || marker!=line.lastIndexOf(",\\"crc32\\":")) return;
  String crcText=line.substring(marker+9);
  if(!crcText.endsWith("}")) return;
  crcText.remove(crcText.length()-1);
  if(!crcText.length()) return;
  for(size_t i=0;i<crcText.length();++i) if(!isDigit(crcText[i])) return;
  char* end=nullptr; uint32_t supplied=(uint32_t)strtoul(crcText.c_str(),&end,10);
  if(!end || *end!='\\0') return;
  String canonical=line.substring(0,marker)+"}";
  if(crc32((const uint8_t*)canonical.c_str(),canonical.length())!=supplied) return;
  StaticJsonDocument<512> d;
  if(deserializeJson(d,line) || d["v"].as<int>()!=1) return;
  const char* type=d["type"]|"";
  const char* device=d["device"]|"";
  if(!device[0] || !strcmp(device,"broadcast")) return;
  if(!strcmp(type,"IDENTIFY")) sendIdentify();
}
static void startNetwork(){
  WiFi.persistent(false); WiFi.setAutoReconnect(true); WiFi.mode(WIFI_OFF); delay(50);
  if(!strcmp(SPP_WIFI_MODE,"STA") && strlen(SPP_WIFI_SSID)){
    WiFi.mode(WIFI_STA); WiFi.begin(SPP_WIFI_SSID,SPP_WIFI_PASSWORD);
  }else{
    WiFi.mode(WIFI_AP); String ssid="SolarPV-Setup-"+String(ESP.getChipId(),HEX);
    WiFi.softAP(ssid.c_str(),SPP_AP_PASSWORD);
  }
  tcp.begin(); tcp.setNoDelay(true); udp.begin(UDP_PORT);
}
static void discovery(){
  int n=udp.parsePacket(); if(!n)return;
  char buf[64]; int len=udp.read(buf,sizeof(buf)-1); if(len<0)return; buf[len]=0;
  if(strcmp(buf,"SPP_DISCOVER/1\n") && strcmp(buf,"SPP_DISCOVER/1"))return;
  StaticJsonDocument<256> d; d["service"]="solar-power-plant"; d["device_id"]=deviceId; d["model"]=MODEL; d["tcp_port"]=TCP_PORT; d["firmware"]=FW_VERSION; d["protocol"]=1; d["wifi_mode"]=(WiFi.getMode()==WIFI_AP)?"AP":"STA";
  String out; serializeJson(d,out); udp.beginPacket(udp.remoteIP(),udp.remotePort()); udp.write((const uint8_t*)out.c_str(),out.length()); udp.endPacket();
}
static void networkLoop(){
  if(WiFi.getMode()==WIFI_STA && WiFi.status()!=WL_CONNECTED && millis()-lastReconnect>10000){lastReconnect=millis();WiFi.reconnect();}
  discovery();
  if(!client || !client.connected()){WiFiClient incoming=tcp.available(); if(incoming){client.stop();client=incoming;client.setNoDelay(true);}}
  if(client && client.connected()){
    static String line; while(client.available()){char c=client.read();if(c=='\n'){handleLine(line);line="";}else if(line.length()<2048)line+=c;else line="";}
  }
}
static void timeLoop(){
  if(millis()-lastTime<1000)return; lastTime=millis();
  String t; bool ok=readRtc(t); StaticJsonDocument<256> p; p["source"]="DS3231"; p["quality"]=ok?"valid":"invalid";
  if(ok)p["rtc_utc"]=t; else p["rtc_utc"]=nullptr;
  sendFrame("TIME",p,ok);
}
static void statusLoop(){
  if(millis()-lastStatus<5000)return;lastStatus=millis();
  StaticJsonDocument<512> p; p["uptime_seconds"]=millis()/1000; p["wifi_mode"]=(WiFi.getMode()==WIFI_AP)?"AP":"STA";
  p["wifi_state"]=(WiFi.getMode()==WIFI_AP || WiFi.status()==WL_CONNECTED)?"connected":"disconnected";
  p["rtc_state"]=rtcPresent?"available":"unavailable"; p["ip"]=(WiFi.getMode()==WIFI_AP)?WiFi.softAPIP().toString():WiFi.localIP().toString();
  sendFrame("DEVICE_STATUS",p,true);
}
void appSetup(){
  Serial.begin(115200); Serial.setDebugOutput(false); delay(100);
  deviceId="spp-"+String(ESP.getChipId(),HEX); Wire.begin(4,5); Wire.setClock(50000);
  String t; rtcPresent=readRtc(t); startNetwork();

}
void appLoop(){
  static String serialLine;
  while(Serial.available()){char c=Serial.read();if(c=='\n'){handleLine(serialLine);serialLine="";}else if(serialLine.length()<2048)serialLine+=c;else serialLine="";}
  networkLoop(); timeLoop(); statusLoop(); yield();
}

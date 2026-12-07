#pragma once
#include <Arduino.h>
#include <ArduinoJson.h>
namespace ProtocolV1 {
uint32_t crc32(const uint8_t* bytes,size_t length);
String encode(const char* type,const char* deviceId,uint32_t sequence,const String& timestampUtc,JsonVariantConst payload);
bool decode(const String& line,StaticJsonDocument<4096>& document,String& messageType);
}

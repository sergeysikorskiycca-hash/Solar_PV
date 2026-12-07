#pragma once
#include <Arduino.h>
class AccessPointService {
public:
  bool begin(const char* password,const String& deviceSuffix);
  String ipAddress() const;
};

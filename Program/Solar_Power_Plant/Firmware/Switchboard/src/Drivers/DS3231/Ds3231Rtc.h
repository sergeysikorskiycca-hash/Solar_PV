#pragma once
#include <Arduino.h>
class Ds3231Rtc {
public:
  void begin();
  bool readUtc(String& isoUtc, bool& qualityValid);
  bool writeUtc(const String& isoUtc);
  bool isAvailable() const;
private:
  bool _available = false;
};

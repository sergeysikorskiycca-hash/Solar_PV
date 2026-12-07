#pragma once
#include <Arduino.h>
class UsbSerialService {
public:
  typedef void (*LineHandler)(const String& line);
  void begin(uint32_t baudRate);
  void poll(LineHandler handler);
  void send(const String& frame);
private:
  String _line;
  bool _discarding=false;
};

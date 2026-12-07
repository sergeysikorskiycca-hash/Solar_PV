#include "UsbSerialService.h"
#include "../../Core/DeviceIdentity.h"
void UsbSerialService::begin(uint32_t baudRate){
  Serial.begin(baudRate);Serial.setDebugOutput(false);_line.reserve(SPP_MAX_FRAME_BYTES);
}
void UsbSerialService::poll(LineHandler handler){
  while(Serial.available()>0){
    const char c=(char)Serial.read();
    if(c=='\n'){if(!_discarding&&_line.length()&&handler)handler(_line);_line="";_discarding=false;continue;}
    if(c=='\r')continue;
    if(!_discarding){if(_line.length()<SPP_MAX_FRAME_BYTES-1)_line+=c;else{_line="";_discarding=true;}}
  }
}
void UsbSerialService::send(const String& frame){if(frame.length())Serial.print(frame);}

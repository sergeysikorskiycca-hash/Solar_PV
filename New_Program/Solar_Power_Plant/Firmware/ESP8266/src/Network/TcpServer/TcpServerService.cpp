#include "TcpServerService.h"
#include "../../Core/DeviceIdentity.h"
void TcpServerService::begin(uint16_t port){
  (void)port;_server.begin();_server.setNoDelay(true);_line.reserve(SPP_MAX_FRAME_BYTES);
}
void TcpServerService::poll(LineHandler handler){
  if(!_client||!_client.connected()){
    _client.stop();WiFiClient incoming=_server.available();
    if(incoming){_client=incoming;_client.setNoDelay(true);_line="";_discarding=false;}
  }
  if(!_client||!_client.connected())return;
  while(_client.available()>0){
    const char c=(char)_client.read();
    if(c=='\n'){
      if(!_discarding&&_line.length()&&handler)handler(_line);
      _line="";_discarding=false;continue;
    }
    if(c=='\r')continue;
    if(!_discarding){
      if(_line.length()<SPP_MAX_FRAME_BYTES-1)_line+=c;
      else{_line="";_discarding=true;}
    }
  }
}
void TcpServerService::send(const String& frame){if(_client&&_client.connected()&&frame.length())_client.print(frame);}
bool TcpServerService::hasClient()const{return _client&&_client.connected();}

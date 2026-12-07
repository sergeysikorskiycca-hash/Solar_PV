#include "ProtocolV1.h"
#include "../../Core/DeviceIdentity.h"
#include <stdlib.h>
#include <string.h>
namespace ProtocolV1 {
uint32_t crc32(const uint8_t* bytes,size_t length){
  uint32_t crc=0xFFFFFFFFUL;
  for(size_t i=0;i<length;++i){crc^=bytes[i];for(uint8_t b=0;b<8;++b)crc=(crc&1)?(crc>>1)^0xEDB88320UL:crc>>1;}
  return crc^0xFFFFFFFFUL;
}
String encode(const char* type,const char* deviceId,uint32_t sequence,const String& timestampUtc,JsonVariantConst payload){
  DynamicJsonDocument envelope(3072);
  envelope["v"]=SPP_PROTOCOL_VERSION;envelope["type"]=type;
  envelope["id"]=String("m-")+String(sequence);envelope["seq"]=sequence;
  envelope["device"]=deviceId;envelope["timestamp"]=timestampUtc;
  envelope["payload"].set(payload);
  if(envelope.overflowed())return String();
  String output;serializeJson(envelope,output);
  if(!output.length()||output[output.length()-1]!='}')return String();
  const uint32_t sum=crc32(reinterpret_cast<const uint8_t*>(output.c_str()),output.length());
  output.remove(output.length()-1);output+=",\"crc32\":";output+=String(sum);output+="}\n";
  return output.length()<=SPP_MAX_FRAME_BYTES?output:String();
}
bool decode(const String& line,StaticJsonDocument<4096>& doc,String& messageType){
  if(!line.length()||line.length()+1>SPP_MAX_FRAME_BYTES||line.indexOf('\r')>=0||line.indexOf('\n')>=0)return false;
  const String marker=",\"crc32\":";const int at=line.indexOf(marker);
  if(at<=0||at!=line.lastIndexOf(marker))return false;
  String digits=line.substring(at+marker.length());
  if(!digits.endsWith("}"))return false;digits.remove(digits.length()-1);
  if(!digits.length())return false;
  for(size_t i=0;i<digits.length();++i)if(digits[i]<'0'||digits[i]>'9')return false;
  char* end=nullptr;const unsigned long supplied=strtoul(digits.c_str(),&end,10);
  if(!end||*end!='\0'||supplied>0xFFFFFFFFUL||String(static_cast<uint32_t>(supplied))!=digits)return false;
  const String canonical=line.substring(0,at)+"}";
  if(crc32(reinterpret_cast<const uint8_t*>(canonical.c_str()),canonical.length())!=supplied)return false;
  doc.clear();if(deserializeJson(doc,line)||doc.overflowed()||!doc.is<JsonObject>())return false;
  if(!doc["v"].is<int>()||doc["v"].as<int>()!=SPP_PROTOCOL_VERSION
    ||!doc["type"].is<const char*>()||!doc["id"].is<const char*>()
    ||!doc["device"].is<const char*>()||!doc["timestamp"].is<const char*>()
    ||!doc["seq"].is<uint64_t>()||!doc["payload"].is<JsonObject>())return false;
  const char* type=doc["type"],*id=doc["id"],*device=doc["device"],*ts=doc["timestamp"];
  if(!type||!type[0]||strlen(type)>48||!id||!id[0]||strlen(id)>64
    ||!device||!device[0]||strlen(device)>64||!ts)return false;
  const size_t n=strlen(ts);if(n<20||ts[n-1]!='Z')return false;
  messageType=type;return true;
}
}

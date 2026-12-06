#include "Ds3231Rtc.h"
#include <Wire.h>
namespace {
const uint8_t RTC_ADDRESS=0x68;
uint8_t fromBcd(uint8_t v){return static_cast<uint8_t>((v>>4)*10+(v&15));}
bool validBcd(uint8_t v,uint8_t mask,uint8_t max){
  v&=mask; if((v&15)>9 || ((v>>4)&15)>9)return false; return fromBcd(v)<=max;
}
bool leap(uint16_t y){return (y%4==0 && y%100!=0)||y%400==0;}
uint8_t monthDays(uint16_t y,uint8_t m){
  static const uint8_t d[]={31,28,31,30,31,30,31,31,30,31,30,31};
  return m==2?(leap(y)?29:28):d[m-1];
}
}
void Ds3231Rtc::begin(){Wire.begin(4,5);Wire.setClock(50000);String ignored;bool qualityValid=false;_available=readUtc(ignored,qualityValid);}
bool Ds3231Rtc::readUtc(String& isoUtc,bool& qualityValid){
  qualityValid=false;
  Wire.beginTransmission(RTC_ADDRESS);Wire.write((uint8_t)0);
  if(Wire.endTransmission(false)!=0 || Wire.requestFrom(RTC_ADDRESS,(uint8_t)7)!=7){_available=false;return false;}
  const uint8_t rs=Wire.read(),rm=Wire.read(),rh=Wire.read();Wire.read();
  const uint8_t rd=Wire.read(),rmo=Wire.read(),ry=Wire.read();
  if((rs&0x80)||!validBcd(rs,0x7f,59)||!validBcd(rm,0x7f,59)
      ||!validBcd(rd,0x3f,31)||!validBcd(rmo,0x1f,12)||!validBcd(ry,0xff,99)){
    _available=false;return false;
  }
  uint8_t hour=0;
  if(rh&0x40){
    if(!validBcd(rh,0x1f,12)){_available=false;return false;}
    uint8_t h=fromBcd(rh&0x1f);if(h<1||h>12){_available=false;return false;}
    hour=h%12;if(rh&0x20)hour+=12;
  }else{
    if(!validBcd(rh,0x3f,23)){_available=false;return false;}
    hour=fromBcd(rh&0x3f);
  }
  const uint8_t sec=fromBcd(rs&0x7f),min=fromBcd(rm&0x7f),day=fromBcd(rd&0x3f),month=fromBcd(rmo&0x1f);
  const uint16_t year=static_cast<uint16_t>(2000+fromBcd(ry))+((rmo&0x80)?100:0);
  if(month<1||month>12||day<1||day>monthDays(year,month)){_available=false;return false;}
  char out[32];snprintf(out,sizeof(out),"%04u-%02u-%02uT%02u:%02u:%02u.0000000Z",year,month,day,hour,min,sec);
  isoUtc=out;
  // A set OSF flag makes the reading unverified, but does not hide the readable clock value.
  Wire.beginTransmission(RTC_ADDRESS);Wire.write((uint8_t)0x0f);
  if(Wire.endTransmission(false)==0&&Wire.requestFrom(RTC_ADDRESS,(uint8_t)1)==1)
    qualityValid=(Wire.read()&0x80)==0;
  _available=true;return true;
}
bool Ds3231Rtc::isAvailable()const{return _available;}

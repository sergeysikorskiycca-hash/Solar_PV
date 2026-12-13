#include "Ds3231Rtc.h"
#include <Wire.h>
namespace {
const uint8_t RTC_ADDRESS=0x68, REG_TIME=0x00, REG_STATUS=0x0F, STATUS_OSF=0x80;
struct UtcParts { uint16_t year; uint8_t month,day,hour,minute,second; };
uint8_t toBcd(uint8_t v){return static_cast<uint8_t>(((v/10)<<4)|(v%10));}
uint8_t fromBcd(uint8_t v){return static_cast<uint8_t>((v>>4)*10+(v&15));}
bool validBcd(uint8_t v,uint8_t mask,uint8_t max){
  v&=mask;return (v&15)<=9&&((v>>4)&15)<=9&&fromBcd(v)<=max;
}
bool leap(uint16_t y){return (y%4==0&&y%100!=0)||y%400==0;}
uint8_t monthDays(uint16_t y,uint8_t m){
  static const uint8_t d[]={31,28,31,30,31,30,31,31,30,31,30,31};
  return m==2?(leap(y)?29:28):d[m-1];
}
bool parseUtc(const String& s,UtcParts& p){
  if(s.length()<20||s[4]!='-'||s[7]!='-'||s[10]!='T'||s[13]!=':'||s[16]!=':'||s[s.length()-1]!='Z')return false;
  for(uint8_t i=0;i<19;++i){
    if(i==4||i==7||i==10||i==13||i==16)continue;
    if(s[i]<'0'||s[i]>'9')return false;
  }
  if(s.length()>20){
    if(s[19]!='.'||s.length()<22||s.length()>28)return false;
    for(size_t i=20;i<s.length()-1;++i)if(s[i]<'0'||s[i]>'9')return false;
  }
  p.year=s.substring(0,4).toInt();p.month=s.substring(5,7).toInt();
  p.day=s.substring(8,10).toInt();p.hour=s.substring(11,13).toInt();
  p.minute=s.substring(14,16).toInt();p.second=s.substring(17,19).toInt();
  return p.year>=2000&&p.year<=2199&&p.month>=1&&p.month<=12
    &&p.day>=1&&p.day<=monthDays(p.year,p.month)
    &&p.hour<=23&&p.minute<=59&&p.second<=59;
}
bool sameOrNextSecond(const UtcParts& expected,const UtcParts& actual){
  if(expected.year==actual.year&&expected.month==actual.month&&expected.day==actual.day
    &&expected.hour==actual.hour&&expected.minute==actual.minute&&expected.second==actual.second)return true;
  UtcParts next=expected;
  if(++next.second>59){next.second=0;if(++next.minute>59){next.minute=0;if(++next.hour>23){
    next.hour=0;if(++next.day>monthDays(next.year,next.month)){next.day=1;if(++next.month>12){next.month=1;++next.year;}}
  }}}
  return next.year==actual.year&&next.month==actual.month&&next.day==actual.day
    &&next.hour==actual.hour&&next.minute==actual.minute&&next.second==actual.second;
}
uint8_t weekday(uint16_t y,uint8_t m,uint8_t d){
  if(m<3){m+=12;--y;}
  const uint16_t c=y/100,yy=y%100;
  const uint8_t z=(d+(13*(m+1))/5+yy+yy/4+c/4+5*c)%7;
  return static_cast<uint8_t>(z==0?7:z);
}
bool readReg(uint8_t reg,uint8_t& value){
  Wire.beginTransmission(RTC_ADDRESS);Wire.write(reg);
  if(Wire.endTransmission(false)!=0||Wire.requestFrom(RTC_ADDRESS,(uint8_t)1)!=1)return false;
  value=Wire.read();return true;
}
bool writeReg(uint8_t reg,uint8_t value){
  Wire.beginTransmission(RTC_ADDRESS);Wire.write(reg);Wire.write(value);
  return Wire.endTransmission()==0;
}
}
void Ds3231Rtc::begin(){
  Wire.begin(4,5);Wire.setClock(50000);
  String ignored;bool quality=false;_available=readUtc(ignored,quality);
}
bool Ds3231Rtc::readUtc(String& isoUtc,bool& qualityValid){
  qualityValid=false;
  Wire.beginTransmission(RTC_ADDRESS);Wire.write(REG_TIME);
  if(Wire.endTransmission(false)!=0||Wire.requestFrom(RTC_ADDRESS,(uint8_t)7)!=7){_available=false;return false;}
  const uint8_t rs=Wire.read(),rm=Wire.read(),rh=Wire.read();Wire.read();
  const uint8_t rd=Wire.read(),rmo=Wire.read(),ry=Wire.read();
  if((rs&0x80)||(rm&0x80)||(rh&0x80)||(rd&0xC0)||(rmo&0x60)
    ||!validBcd(rs,0x7f,59)||!validBcd(rm,0x7f,59)
    ||!validBcd(rd,0x3f,31)||!validBcd(rmo,0x1f,12)||!validBcd(ry,0xff,99)){
    _available=false;return false;
  }
  uint8_t hour=0;
  if(rh&0x40){
    if(!validBcd(rh,0x1f,12)){_available=false;return false;}
    const uint8_t h=fromBcd(rh&0x1f);if(h<1||h>12){_available=false;return false;}
    hour=h%12;if(rh&0x20)hour+=12;
  }else{
    if(!validBcd(rh,0x3f,23)){_available=false;return false;}
    hour=fromBcd(rh&0x3f);
  }
  const uint8_t sec=fromBcd(rs&0x7f),min=fromBcd(rm&0x7f);
  const uint8_t day=fromBcd(rd&0x3f),month=fromBcd(rmo&0x1f);
  const uint16_t year=2000+fromBcd(ry)+((rmo&0x80)?100:0);
  if(month<1||month>12||day<1||day>monthDays(year,month)){_available=false;return false;}
  char out[32];snprintf(out,sizeof(out),"%04u-%02u-%02uT%02u:%02u:%02u.0000000Z",year,month,day,hour,min,sec);
  isoUtc=out;
  uint8_t status=0;if(readReg(REG_STATUS,status))qualityValid=(status&STATUS_OSF)==0;
  _available=true;return true;
}
bool Ds3231Rtc::writeUtc(const String& isoUtc){
  UtcParts p;if(!parseUtc(isoUtc,p))return false;
  Wire.beginTransmission(RTC_ADDRESS);Wire.write(REG_TIME);
  Wire.write(toBcd(p.second));Wire.write(toBcd(p.minute));Wire.write(toBcd(p.hour));
  Wire.write(weekday(p.year,p.month,p.day));Wire.write(toBcd(p.day));
  Wire.write(static_cast<uint8_t>(toBcd(p.month)|(p.year>=2100?0x80:0)));
  Wire.write(toBcd(static_cast<uint8_t>(p.year%100)));
  if(Wire.endTransmission()!=0){_available=false;return false;}
  uint8_t status=0;
  if(!readReg(REG_STATUS,status)||!writeReg(REG_STATUS,static_cast<uint8_t>(status&~STATUS_OSF))){
    _available=false;return false;
  }
  String verified;bool quality=false;UtcParts actual;
  if(!readUtc(verified,quality)||!quality||!parseUtc(verified,actual)
    ||!sameOrNextSecond(p,actual)){_available=false;return false;}
  _available=true;return true;
}
bool Ds3231Rtc::isAvailable()const{return _available;}

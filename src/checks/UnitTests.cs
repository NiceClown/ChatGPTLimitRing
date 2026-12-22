using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Drawing;
using LimitRing;
using Map=System.Collections.Generic.Dictionary<string,object>;
class Test{
 static int checks;
 static void TestThat(bool pass, string name){if(!pass)throw new Exception(name);checks++;}
 static Map Obj(string s){return (Map)new JavaScriptSerializer().DeserializeObject(s.Replace('\'','"'));}
 static void Main(){
  Reading r;
  TestThat(Quota.Parse(Obj("{}"),false,out r)&&r==null,"empty object");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':null}}}"),false,out r)&&r==null,"null");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':0}}}"),false,out r)&&r.Remaining==100,"actual zero");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':100}}}"),false,out r)&&r.Remaining==0,"actual full");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':101}}}"),false,out r)&&r==null,"invalid");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':70,'resetsAt':1000}}}"),false,out r)&&r==null,"expired");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'primary':{'usedPercent':52}},'rateLimitsByLimitId':{'codex':{'primary':{'usedPercent':18.5}}}}"),false,out r)&&r.Remaining==81.5,"multi bucket");
  TestThat(!Quota.Parse(Obj("{'rateLimits':{'limitId':'other','primary':{'usedPercent':49}}}"),true,out r),"wrong notification");
  TestThat(Quota.Parse(Obj("{'rateLimits':{'limitId':'codex','primary':{'usedPercent':61}}}"),true,out r)&&r.Remaining==39,"notification");
  r.Received=DateTime.UtcNow.AddSeconds(-95);
  TestThat(!r.Fresh,"old sample");
  var a=Anchor.Create(new IntPtr(4),new Rectangle(-1600,904,1600,48),new Rectangle(-544,904,44,48),new Rectangle(-534,916,24,24),96);
  TestThat(a!=null&&a.Diameter==32&&a.Surface.X==-539,"negative multi-monitor coordinates");
  var b=Anchor.Create(new IntPtr(6),new Rectangle(100,1300,2500,72),new Rectangle(300,1300,400,72),new Rectangle(315,1318,36,36),144);
  TestThat(b!=null&&b.Diameter==48&&b.Surface.X==308,"DPI label");
  var pixels=Paint.Pixels(a,50);
  TestThat(pixels[(17*34+17)*4+3]==0,"clear center");
  TestThat(pixels[(17*34+32)*4+3]==255,"opaque clockwise");
  TestThat(pixels[(17*34+1)*4+3]==41,"track opacity");
  Console.WriteLine("PASS: "+checks+" quota, rendering and geometry checks.");
 }
}

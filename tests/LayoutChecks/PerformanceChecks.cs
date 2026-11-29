using System;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using HazzKaraokeHoster.App;
internal static class PerformanceChecks
{
 internal static void Run(string root)
 {
  Directory.CreateDirectory(root);int checks=0;
  void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
  var type=typeof(MainWindow).Assembly.GetType("HazzKaraokeHoster.App.PerformanceProfile")!;
  const BindingFlags stat=BindingFlags.Static|BindingFlags.NonPublic;
  void Laptop(bool value)=>type.GetProperty("Laptop",stat)!.SetValue(null,value);
  int Value(string name)=>(int)type.GetProperty(name,stat)!.GetValue(null)!;
  bool Enabled()=>(bool)type.GetProperty("Laptop",stat)!.GetValue(null)!;
  var file=Path.Combine(root,"performance.json");
  type.GetMethod("Load",stat)!.Invoke(null,[file+".absent"]);Check(Enabled(),"new installs default to laptop mode");
  Laptop(false);type.GetMethod("Save",stat)!.Invoke(null,[file]);Laptop(true);type.GetMethod("Load",stat)!.Invoke(null,[file]);Check(!Enabled(),"full mode survives settings round trip");
  Laptop(true);type.GetMethod("Save",stat)!.Invoke(null,[file]);Laptop(false);type.GetMethod("Load",stat)!.Invoke(null,[file]);Check(Enabled(),"laptop mode survives settings round trip");
  File.WriteAllText(file,"corrupt");Laptop(false);type.GetMethod("Load",stat)!.Invoke(null,[file]);Check(Enabled(),"damaged settings fall back to laptop mode");
  Check(Value("PreviewWidth")==480&&Value("PreviewHeight")==270&&Value("PreviewMilliseconds")==350,"laptop host snapshots are bounded to 480 by 270 at 350 ms");
  Check(Value("LedMilliseconds")==66&&Value("HostDisplayMilliseconds")==200,"cosmetic updates are reduced independently of fades");
  var host=(MainWindow)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
  const BindingFlags inst=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
  foreach(var name in new[]{"_deck1StemPreparation","_deck2StemPreparation"}) {
    var field=typeof(MainWindow).GetField(name,inst)!;field.SetValue(host,Activator.CreateInstance(field.FieldType,true));
  }
  var status=new TextBlock();typeof(MainWindow).GetField("DjStemAutoStatus",inst)!.SetValue(host,status);
  typeof(MainWindow).GetMethod("RefreshQueuedStemPreparation",inst)!.Invoke(host,null);
  typeof(MainWindow).GetMethod("WarmSharedStemEngine",inst)!.Invoke(host,null);
  Check(status.Text.Contains("Laptop mode"),"laptop mode skips speculative queued stem work");
  var engine=typeof(MainWindow).Assembly.GetType("HazzKaraokeHoster.App.LiveStemEngine")!;
  Check((int)engine.GetProperty("ProcessStarts",stat)!.GetValue(null)! == 0,"entering laptop DJ mode never launches the stem model");
  Laptop(false);Check(Value("PreviewWidth")==960&&Value("PreviewMilliseconds")==150&&Value("LedMilliseconds")==33,"full mode restores original refresh budgets");
  Laptop(true);Console.WriteLine($"ALL {checks} PERFORMANCE CHECKS PASSED");
 }
}

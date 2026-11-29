using System.IO;
using System.Text.Json;
using NAudio.Wave;
using HazzKaraokeHoster.Playback;
using HazzKaraokeHoster.App;
internal static class BeatMusicChecks {
 internal static int Run(string queue,string root) {
 Directory.CreateDirectory(root);
 using var doc=JsonDocument.Parse(File.ReadAllText(queue));
 MusicBeatAnalysisService.CacheDirectory=Path.Combine(root,"cache");
 var grids=new List<BeatGridAnalysis>();
 int fileIndex=0;
 foreach(var path in doc.RootElement.EnumerateObject().SelectMany(p=>p.Value.EnumerateArray()).Select(x=>x.GetProperty("FilePath").GetString()!).Distinct().Take(8)) {
 using var reader=new MediaFoundationReader(path);var source=reader.ToSampleProvider();int rate=source.WaveFormat.SampleRate,ch=source.WaveFormat.Channels;
 var buffer=new float[16384*ch];var hp=new double[ch];var previous=new double[ch];var lp=new double[ch];var lp2=new double[ch];
 double a=Math.Exp(-2*Math.PI*30/rate),k=1-Math.Exp(-2*Math.PI*180/rate);
 var full=new List<float>();var low=new List<float>();long frame=0,bucket=0;int frames=0;double sum=0,lsum=0;int read;
 while((read=source.Read(buffer,0,buffer.Length))>0) for(int i=0;i+ch<=read;i+=ch,frame++) {
 long next=frame*100/rate;if(next!=bucket){full.Add((float)Math.Sqrt(sum/Math.Max(1,frames)));low.Add((float)Math.Sqrt(lsum/Math.Max(1,frames)));sum=lsum=0;frames=0;bucket=next;}
 for(int c=0;c<ch;c++){double x=buffer[i+c];hp[c]=a*(hp[c]+x-previous[c]);previous[c]=x;lp[c]+=k*(hp[c]-lp[c]);lp2[c]+=k*(lp[c]-lp2[c]);sum+=x*x/ch;lsum+=lp2[c]*lp2[c]/ch;}frames++;
 }
 if(frames>0){full.Add((float)Math.Sqrt(sum/frames));low.Add((float)Math.Sqrt(lsum/frames));}
 var f=BeatGridAnalyzer.Analyze(full.ToArray());var l=BeatGridAnalyzer.Analyze(low.ToArray());
 Console.WriteLine($"{Path.GetFileName(path)} FULL {f.Bpm:F3}/{f.Confidence:F3} LOW {l.Bpm:F3}/{l.Confidence:F3} offset {l.Offset:F3}");
 var actual=Task.Run(()=>MusicBeatAnalysisService.AnalyzeAsync(path,CancellationToken.None)).GetAwaiter().GetResult();
 Console.WriteLine($"  SERVICE {actual.Bpm:F3} BPM / confidence {actual.Confidence:F3} / reliable {actual.Reliable}");
 if(!actual.Reliable) throw new Exception("Dance-track grid still rejected: "+Path.GetFileName(path));
 grids.Add(actual);
 File.WriteAllText(Path.Combine(root,$"{fileIndex++}.json"),JsonSerializer.Serialize(new {Path=path,Full=full,Low=low}));
 }
 int plans=0;
 for(int i=1;i<grids.Count;i++) foreach(var pair in new[]{(grids[i-1],grids[i]),(grids[i],grids[i-1])}) {
 var plan=SmartMixPlanner.Plan(pair.Item1,pair.Item2,120,1,1,0,4);
 if(!plan.BeatMatched)throw new Exception("Unexpected real-music fallback: "+plan.Description);
 plans++;
 }
 Console.WriteLine($"PASS {grids.Count} real MP3 grids accepted and {plans} transition plans beatmatched in both directions");
 return 0;
 }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
namespace Lunarion
{
    public partial class App
    {
        async Task Check(Package package)
        {
            var name=Path.GetFileNameWithoutExtension(package.FileName);
            void Assert(bool ok,string label)
            {
                if(!ok) throw new InvalidOperationException(label);
                File.AppendAllText(Path.Combine(smoke,"web.txt"),name+" "+label+Environment.NewLine);
            }
            await Task.Delay(850);
            var core=session.Core;
            Assert(await core.ExecuteScriptAsync("!!window.Lunarion && !!document.querySelector('canvas') && window.drawn>0")=="true","API and canvas");
            if(package.Audio && !package.Designed)
                Assert(await core.ExecuteScriptAsync("window.audioReady && audio.bands.length===26 && Number.isFinite(audio.bass)")=="true","Audio API");
            if(package.Designed)
            {
                Assert(await core.ExecuteScriptAsync("!!photo && s.clockX===28")=="true","packaged photo and clock");
                Assert((await session.Capture()).Length>4000,"packaged rendering");
                return;
            }
            var first=await session.Capture();
            Assert(first.Length>4000,"Rendered preview");
            File.WriteAllBytes(Path.Combine(smoke,name+".png"),first);
            await Task.Delay(260);
            Assert(!first.SequenceEqual(await session.Capture()),"Animation");
            Assert(!core.Settings.AreHostObjectsAllowed && !core.Settings.IsWebMessageEnabled,"Host bridge disabled");
            await core.ExecuteScriptAsync("window.blocked=false;fetch('https://unreachable.invalid/').catch(()=>window.blocked=true);");
            await Task.Delay(250);
            Assert(await core.ExecuteScriptAsync("window.blocked")=="true","External fetch blocked");
            var report=await Usage();
            Assert(!report.Contains("· 0 из"),"Web process counters");
            File.AppendAllText(Path.Combine(smoke,"web.txt"),name+" "+report+Environment.NewLine);
            var key=package.Options.First(p=>p.Value.Type=="slider");
            package.Values[key.Key]=key.Value.Min;
            session.Refresh();
            await Task.Delay(350);
            Assert(await core.ExecuteScriptAsync("window.options."+key.Key)==key.Value.Min.ToString(),"Live options");
            package.Save();
            var reopened=new Package(package.FileName);
            Assert(Equals(reopened.Values[key.Key],key.Value.Min),"Saved settings round trip");
            package.Reset(); package.Save();
            if(name=="CosmicRift")
            {
                var local=Path.Combine(smoke,"test.html");
                File.WriteAllText(local,"<!doctype html><script src='test.js'></script>");
                File.WriteAllText(Path.Combine(smoke,"test.js"),"window.assetLoaded=true;");
                File.WriteAllText(Path.ChangeExtension(local,".json"),"{\"files\":[\"test.js\"]}");
                Assert(new Package(local).Resources.Count==2,"Declared asset");
                File.WriteAllText(Path.ChangeExtension(local,".json"),"{\"files\":[\"../outside.js\"]}");
                bool rejected=false;
                try {new Package(local);} catch(InvalidDataException) {rejected=true;}
                Assert(rejected,"Parent paths rejected");
            }
            session.PauseRequested=true;
            for(int i=0;i<50 && !session.Paused;i++) await Task.Delay(100);
            Assert(session.Paused,"Pause");
            session.PauseRequested=false;
            for(int i=0;i<50 && session.Paused;i++) await Task.Delay(100);
            Assert(!session.Paused && await core.ExecuteScriptAsync("!!window.Lunarion")=="true","Resume");
        }
    }
}

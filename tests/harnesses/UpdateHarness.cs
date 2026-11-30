using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using RongView;

namespace RongView { internal static class RongViewDiagnostics { internal static void LogException(string area, Exception ex) { } } }

internal static class UpdateHarness
{
    private static string root, package, zip;
    private static byte[] manifest;
    private static UpdateRelease release;
    private static int passed;
    private static void Assert(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); passed++; Console.WriteLine("PASS " + name); }
    private static void Reject(Action action, string name) { bool failed = false; try { action(); } catch { failed = true; } Assert(failed, name); }
    private static string NewFolder(string name) { var path = Path.Combine(root, name + "-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
    private static void Write(string folder, string relative, string value)
    { var path = Path.Combine(folder, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, value, new UTF8Encoding(false)); }
    private static void Checksums(string folder)
    {
        File.WriteAllLines(Path.Combine(folder, "SHA256SUMS.txt"), Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetFileName(p) != "SHA256SUMS.txt")
            .Select(p => UpdateProtocol.HashFile(p) + "  " + p.Substring(folder.Length + 1).Replace('\\','/')), new UTF8Encoding(false));
    }
    private static string OldInstall(bool installed)
    {
        var target = NewFolder("安装 path 空格");
        File.Copy(Path.Combine(root,"1.1.1.exe"),Path.Combine(target,"RongView.exe"));
        File.Copy(Path.Combine(root,"RongView.Updater.exe"),Path.Combine(target,"RongView.Updater.exe"));
        Write(target,"icons/old.svg","old"); Write(target,"icons/custom.svg","original"); Write(target,"README.md","old readme");
        Checksums(target);
        Write(target,"icons/custom.svg","user modified"); Write(target,"私人照片.png","user image"); Write(target,"settings.ini","personal");
        if (installed) Write(target,UpdateInstaller.Marker,"{\"product\":\"RongView\",\"version\":\"1.1.1\",\"files\":[\"RongView.exe\"],\"isolated\":true}");
        return target;
    }
    private static byte[] Signed(XmlDocument payload)
    {
        using(var rsa = new RSACryptoServiceProvider())
        {
            rsa.PersistKeyInCsp=false; rsa.FromXmlString(File.ReadAllText(Path.Combine(root,"test-key.xml")));
            var bytes=Encoding.UTF8.GetBytes(payload.OuterXml);
            var env=new XmlDocument(); env.LoadXml("<RongViewUpdate schema='1'><Payload/><Signature/></RongViewUpdate>");
            env.SelectSingleNode("//Payload").InnerText=Convert.ToBase64String(bytes);
            env.SelectSingleNode("//Signature").InnerText=Convert.ToBase64String(rsa.SignData(bytes,CryptoConfig.MapNameToOID("SHA256")));
            return Encoding.UTF8.GetBytes(env.OuterXml);
        }
    }
    private static XmlDocument Payload()
    {
        var doc=new XmlDocument(); doc.LoadXml("<Release product='RongView' platform='windows-x64' channel='stable'/>");
        var el=doc.DocumentElement; el.SetAttribute("version","1.2.0");
        el.SetAttribute("url","https://github.com/lirirong138/RongView/releases/download/v1.2.0/RongView-1.2.0-win-x64.zip");
        el.SetAttribute("sha256",UpdateProtocol.HashFile(zip)); el.SetAttribute("size",new FileInfo(zip).Length.ToString()); el.InnerText="测试更新说明";
        return doc;
    }
    private static string Extract() { return UpdateInstaller.Extract(zip,NewFolder("stage"),release); }
    private static void ProtocolTests()
    {
        Assert(UpdateProtocol.IsAppFile("svg-renderer/RongView.SvgRenderer.exe"), "official SVG renderer allowed");
        Assert(!UpdateProtocol.IsAppFile("svg-renderer/Other.exe") && !UpdateProtocol.IsAppFile("svg-renderer/RongView.SvgRenderer.exe.config"), "SVG helper allowlist remains exact");
        Assert(UpdateProtocol.Verify(manifest,UpdateTrust.PublicKey).Version=="1.2.0","signed feed accepted");
        var corrupt=(byte[])manifest.Clone(); var text=Encoding.UTF8.GetString(corrupt); text=text.Replace("<Signature>","<Signature>A");
        Reject(()=>UpdateProtocol.Verify(Encoding.UTF8.GetBytes(text),UpdateTrust.PublicKey),"invalid signature rejected");
        var payload=Payload(); payload.DocumentElement.SetAttribute("url","https://evil.example/payload.zip");
        Reject(()=>UpdateProtocol.Verify(Signed(payload),UpdateTrust.PublicKey),"foreign download URL rejected even when signed");
        payload=Payload(); payload.DocumentElement.SetAttribute("version","1.2.0-beta");
        Reject(()=>UpdateProtocol.Verify(Signed(payload),UpdateTrust.PublicKey),"prerelease excluded from stable channel");
        Reject(()=>UpdateProtocol.ReadXml(Encoding.UTF8.GetBytes("<!DOCTYPE x [<!ENTITY a SYSTEM 'file:///c:/Windows/win.ini'>]><x>&a;</x>")),"DTD rejected");
        Reject(()=>UpdateProtocol.ReadXml(new byte[65537]),"oversized manifest rejected");
        Reject(()=>UpdateProtocol.VerifyPackage(Path.Combine(root,"1.1.1.exe"),release),"wrong download rejected");
        Assert(UpdateProtocol.ParseVersion("1.10.0")>UpdateProtocol.ParseVersion("1.9.9"),"numeric version ordering");
        foreach(var path in new[]{"../outside","icons/../../escape","/rooted","icons\\other","icons/a:stream","icons/NUL.txt","icons/end.","icons/a//b"})
            Reject(()=>UpdateProtocol.SafePath(root,path),"unsafe path rejected "+path);
        Reject(()=>UpdateService.Fetch("http://github.com/a",new MemoryStream(),10,null,CancellationToken.None),"HTTP transport rejected");
        var cancel=new CancellationTokenSource(); cancel.Cancel();
        Reject(()=>UpdateService.Fetch(UpdateProtocol.FeedUrl,new MemoryStream(),10,null,cancel.Token),"cancel before network");
    }
    private static void PackageTests()
    {
        var stage=Extract(); Assert(File.Exists(Path.Combine(stage,"RongView.exe")),"full package extracted and hashed");
        foreach (var bad in new[]{"../escape.txt","icons/../../escape.txt","settings.ini","RongView.exe"})
        {
            var malformed=Path.Combine(NewFolder("badzip"),"bad.zip");
            File.Copy(zip,malformed);
            using(var archive=ZipFile.Open(malformed,ZipArchiveMode.Update))
                using(var writer=new StreamWriter(archive.CreateEntry("RongView-1.2.0-win-x64/"+bad).Open())) writer.Write("bad");
            Reject(()=>UpdateInstaller.Extract(malformed,NewFolder("badstage"),release),"malformed archive rejected "+bad);
        }
        var truncated=Path.Combine(NewFolder("truncated"),"package.zip"); File.WriteAllBytes(truncated,File.ReadAllBytes(zip).Take(80).ToArray());
        Reject(()=>UpdateInstaller.Extract(truncated,NewFolder("truncatedstage"),release),"truncated archive rejected");
        var tampered=Path.Combine(NewFolder("tampered"),"package.zip"); File.Copy(zip,tampered);
        using(var archive=ZipFile.Open(tampered,ZipArchiveMode.Update))
        { archive.GetEntry("RongView-1.2.0-win-x64/README.md").Delete(); using(var w=new StreamWriter(archive.CreateEntry("RongView-1.2.0-win-x64/README.md").Open())) w.Write("tamper"); }
        Reject(()=>UpdateInstaller.Extract(tampered,NewFolder("tamperstage"),release),"internal checksum mismatch rejected");
    }
    private static void InstallTests()
    {
        foreach(var installed in new[]{false,true})
        {
            var target=OldInstall(installed); var backup=UpdateInstaller.Install(Extract(),target,"1.2.0",null);
            Assert(FileVersionInfo.GetVersionInfo(Path.Combine(target,"RongView.exe")).ProductVersion=="1.2.0","upgraded "+(installed?"installed":"portable"));
            Assert(File.ReadAllText(Path.Combine(target,"私人照片.png"))=="user image" && File.ReadAllText(Path.Combine(target,"settings.ini"))=="personal","user files preserved");
            Assert(!File.Exists(Path.Combine(target,"icons/old.svg")) && File.ReadAllText(Path.Combine(target,"icons/custom.svg"))=="user modified","obsolete ownership and local modifications");
            Assert(FileVersionInfo.GetVersionInfo(Path.Combine(backup,"RongView.exe")).ProductVersion=="1.1.1","old executable backed up");
            if(installed) Assert(File.ReadAllText(Path.Combine(target,UpdateInstaller.Marker)).Contains("1.2.0"),"install ownership updated");
            Assert(!File.Exists(Path.Combine(target,UpdateProtocol.JournalName)),"committed journal cleared");
        }
        var rollback=OldInstall(true); var before=UpdateProtocol.HashFile(Path.Combine(rollback,"RongView.exe"));
        Reject(()=>UpdateInstaller.Install(Extract(),rollback,"1.2.0",i=>{if(i==5)throw new IOException("Injected failure");}),"injected write failure");
        Assert(UpdateProtocol.HashFile(Path.Combine(rollback,"RongView.exe"))==before && File.ReadAllText(Path.Combine(rollback,"README.md"))=="old readme","rollback restores old files");
        Assert(!File.Exists(Path.Combine(rollback,"VERSION")) && File.ReadAllText(Path.Combine(rollback,UpdateInstaller.Marker)).Contains("1.1.1"),"rollback removes new files and restores marker");
        var locked=OldInstall(false);
        using(File.Open(Path.Combine(locked,"README.md"),FileMode.Open,FileAccess.Read,FileShare.None))
            Reject(()=>UpdateInstaller.Install(Extract(),locked,"1.2.0",null),"locked target aborts safely");
        Assert(FileVersionInfo.GetVersionInfo(Path.Combine(locked,"RongView.exe")).ProductVersion=="1.1.1","locked target leaves current version");
        var interrupted=OldInstall(false); var stage=Extract();
        using(var child=Process.Start(new ProcessStartInfo(typeof(UpdateHarness).Assembly.Location,"--crash \""+stage+"\" \""+interrupted+"\"") {UseShellExecute=false,CreateNoWindow=true}))
        { Assert(child.WaitForExit(10000) && child.ExitCode==91,"simulated process interruption"); }
        Assert(File.Exists(Path.Combine(interrupted,UpdateProtocol.JournalName)),"interrupted journal retained");
        UpdateInstaller.Recover(interrupted); UpdateInstaller.Recover(interrupted);
        Assert(File.ReadAllText(Path.Combine(interrupted,"README.md"))=="old readme" && !File.Exists(Path.Combine(interrupted,"VERSION")),"restart recovery is idempotent");
    }
    private static void ServiceTests()
    {
        var calls=0; bool fail=false, corrupt=false, canceled=false;
        Action<string,Stream,long,Action<long>,CancellationToken> transport=(url,output,max,progress,token)=>{
            calls++; if(fail)throw new System.Net.WebException("offline"); if(canceled)throw new OperationCanceledException();
            var data=url==UpdateProtocol.FeedUrl?manifest:(corrupt?new byte[5]:File.ReadAllBytes(zip)); output.Write(data,0,data.Length); if(progress!=null)progress(data.Length);
        };
        var dataFolder=NewFolder("service"); var service=new UpdateService(dataFolder,root,"1.1.1",transport);
        Assert(service.CheckFrequency==UpdateCheckFrequency.Weekly && service.IsDue(DateTime.UtcNow),"default weekly check enabled");
        service.CheckAsync(false,CancellationToken.None).GetAwaiter().GetResult();
        Assert(service.Status==UpdateStatus.Ready && calls==2,"background check downloads and verifies");
        var checkedAt=service.LastCheckUtc;
        Assert(!service.IsDue(checkedAt.AddDays(7).AddTicks(-1)) && service.IsDue(checkedAt.AddDays(7)),"weekly boundary is exactly seven days");
        var oldCalls=calls; service.CheckAsync(false,CancellationToken.None).GetAwaiter().GetResult();
        Assert(calls==oldCalls,"background service cannot bypass cadence");
        service.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult();
        Assert(calls==oldCalls+1 && service.Status==UpdateStatus.Ready,"manual check bypasses cadence and reuses verified download");
        var restart=new UpdateService(dataFolder,root,"1.1.1",transport); restart.RestoreCachedRelease();
        Assert(restart.Status==UpdateStatus.Ready,"verified download resumes after restart without network");
        fail=true; restart.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult(); fail=false;
        Assert(restart.Status==UpdateStatus.Ready,"feed outage preserves previously verified download");
        restart.CheckFrequency=UpdateCheckFrequency.Monthly; restart.SavePreferences();
        var restored=new UpdateService(dataFolder,root,"1.1.1",transport);
        Assert(restored.CheckFrequency==UpdateCheckFrequency.Monthly && restored.LastCheckUtc==restart.LastCheckUtc && restored.LastAttemptUtc==restart.LastAttemptUtc,"frequency and timestamps persist");
        restored.LastCheckUtc=restored.LastAttemptUtc=new DateTime(2026,1,31,9,0,0,DateTimeKind.Utc);
        Assert(!restored.IsDue(new DateTime(2026,2,28,8,59,59,DateTimeKind.Utc)) && restored.IsDue(new DateTime(2026,2,28,9,0,0,DateTimeKind.Utc)),"monthly cadence handles short months");
        restored.LastCheckUtc=restored.LastAttemptUtc=new DateTime(2028,1,31,9,0,0,DateTimeKind.Utc);
        Assert(!restored.IsDue(new DateTime(2028,2,28,9,0,0,DateTimeKind.Utc)) && restored.IsDue(new DateTime(2028,2,29,9,0,0,DateTimeKind.Utc)),"monthly cadence handles leap years");
        restored.CheckFrequency=(UpdateCheckFrequency)99;
        Assert(restored.CheckFrequency==UpdateCheckFrequency.Weekly,"invalid in-memory cadence falls back to weekly");
        var legacyFolder=NewFolder("legacy-off");
        Write(legacyFolder,"update-settings.xml","<Updates check='false' download='false' skip='1.2.0' frequency='disabled'/>");
        var legacy=new UpdateService(legacyFolder,root,"1.1.1",transport); oldCalls=calls;
        Assert(legacy.CheckFrequency==UpdateCheckFrequency.Weekly && legacy.IsDue(DateTime.UtcNow),"legacy off and invalid cadence cannot disable checks");
        legacy.CheckAsync(false,CancellationToken.None).GetAwaiter().GetResult();
        Assert(legacy.Status==UpdateStatus.Ready && calls==oldCalls+2,"legacy skip and download-off cannot suppress updates");
        Assert(!File.ReadAllText(Path.Combine(legacyFolder,"update-settings.xml")).Contains("false"),"disabled legacy preferences migrate on save");
        var badPrefs=NewFolder("bad-preferences"); Write(badPrefs,"update-settings.xml","not XML");
        Assert(new UpdateService(badPrefs,root,"1.1.1",transport).IsDue(DateTime.UtcNow),"corrupt preferences keep checks enabled");
        restored.LastCheckUtc=restored.LastAttemptUtc=DateTime.UtcNow.AddDays(2);
        Assert(restored.IsDue(DateTime.UtcNow),"clock rollback cannot suppress checks indefinitely");
        var current=new UpdateService(NewFolder("current"),root,"1.3.0",transport); oldCalls=calls;
        current.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult(); Assert(current.Status==UpdateStatus.Current && calls==oldCalls+1,"downgrade never downloaded");
        var broken=new UpdateService(NewFolder("broken"),root,"1.1.1",transport);corrupt=true;
        broken.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult();
        Assert(broken.Status==UpdateStatus.Failed && !File.Exists(Path.Combine(broken.CacheDirectory,"package.zip")) && !File.Exists(Path.Combine(broken.CacheDirectory,"package.download")),"bad download not staged and partial cleaned");
        corrupt=false; fail=true; current.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult();
        Assert(current.Status==UpdateStatus.Failed && !current.IsDue(DateTime.UtcNow),"offline failure is quiet and throttled");
        var offlineFolder=NewFolder("offline"); var offline=new UpdateService(offlineFolder,root,"1.1.1",transport); offline.CheckAsync(false,CancellationToken.None).GetAwaiter().GetResult();
        Assert(offline.LastCheckUtc==DateTime.MinValue && !offline.IsDue(offline.LastAttemptUtc.AddHours(23)) && offline.IsDue(offline.LastAttemptUtc.AddHours(24)),"offline failure retries after one day without losing weekly schedule");
        var failedRestart=new UpdateService(offlineFolder,root,"1.1.1",transport);
        Assert(failedRestart.LastAttemptUtc==offline.LastAttemptUtc && !failedRestart.IsDue(DateTime.UtcNow),"failed-attempt throttle survives restart");
        fail=false; canceled=true; current.CheckAsync(true,CancellationToken.None).GetAwaiter().GetResult();
        Assert(!current.Busy && current.Status==UpdateStatus.Idle,"canceled check releases busy state");
    }
    private static void ProcessTest()
    {
        var target=OldInstall(false);var cache=NewFolder("process-cache");
        File.Copy(zip,Path.Combine(cache,"package.zip"));File.WriteAllBytes(Path.Combine(cache,"update.xml"),manifest);
        File.Copy(Path.Combine(root,"RongView.Updater.exe"),Path.Combine(cache,"RongView.Updater.exe"));
        Process parent=null,helper=null;
        try
        {
            parent=Process.Start(new ProcessStartInfo(Path.Combine(target,"RongView.exe")) {UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden});
            var args="--apply \""+target+"\" \""+cache+"\" "+parent.Id+" "+parent.StartTime.ToUniversalTime().Ticks+" \"Local\\RongView.SingleInstance.v2."+Guid.NewGuid().ToString("N").ToUpperInvariant()+"\"";
            helper=Process.Start(new ProcessStartInfo(Path.Combine(cache,"RongView.Updater.exe"),args) {UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden});
            var until=DateTime.UtcNow.AddSeconds(15);
            while(!File.Exists(Path.Combine(cache,"updater.ready"))&&!helper.HasExited&&DateTime.UtcNow<until)Thread.Sleep(50);
            Assert(File.Exists(Path.Combine(cache,"updater.ready")),"helper validates before shutdown handshake");
            Reject(()=>File.Open(Path.Combine(target,UpdateProtocol.LockName),FileMode.Open,FileAccess.Read,FileShare.ReadWrite),"update gate blocks simultaneous launches");
            Assert(FileVersionInfo.GetVersionInfo(Path.Combine(target,"RongView.exe")).ProductVersion=="1.1.1","running executable remains unchanged");
            File.WriteAllText(Path.Combine(cache,"updater.apply"),"approved");File.WriteAllText(Path.Combine(target,"exit.signal"),"exit");
            Assert(helper.WaitForExit(15000)&&helper.ExitCode==0,"standalone updater exits successfully");
            until=DateTime.UtcNow.AddSeconds(8);
            while(File.ReadAllText(Path.Combine(target,"started.txt"))!="1.2.0"&&DateTime.UtcNow<until)Thread.Sleep(50);
            Assert(File.ReadAllText(Path.Combine(target,"started.txt"))=="1.2.0","updated executable relaunched");
        }
        finally { if(parent!=null){if(!parent.HasExited)parent.Kill();parent.Dispose();} if(helper!=null){if(!helper.HasExited)helper.Kill();helper.Dispose();} }
    }
    private static int Main(string[] args)
    {
        if(args[0]=="--crash") { UpdateInstaller.Install(args[1],args[2],"1.2.0",i=>{if(i==5)Environment.Exit(91);}); return 3; }
        try
        {
            root=args[0];var source=NewFolder("package-source");package=Path.Combine(source,"RongView-1.2.0-win-x64");Directory.CreateDirectory(package);
            File.Copy(Path.Combine(root,"1.2.0.exe"),Path.Combine(package,"RongView.exe"));File.Copy(Path.Combine(root,"RongView.Updater.exe"),Path.Combine(package,"RongView.Updater.exe"));
            Write(package,"VERSION","1.2.0");Write(package,"README.md","new readme");Write(package,"build-info.json","{}");Write(package,"release-manifest.json","{}");Write(package,"Install-RongView.ps1","# test");Write(package,"icons/new.svg","new");Checksums(package);
            zip=Path.Combine(root,"package.zip");
            using(var archive=ZipFile.Open(zip,ZipArchiveMode.Create))
                foreach(var file in Directory.GetFiles(source,"*",SearchOption.AllDirectories))
                    archive.CreateEntryFromFile(file,file.Substring(source.Length+1).Replace('\\','/'));
            manifest=Signed(Payload());release=UpdateProtocol.Verify(manifest,UpdateTrust.PublicKey);
            ProtocolTests();PackageTests();InstallTests();ServiceTests();if(!bool.Parse(args[1]))ProcessTest();
            Console.WriteLine("UPDATES=PASS assertions="+passed);return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}

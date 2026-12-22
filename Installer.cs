using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Windows.Forms;
using System.Drawing;
using Microsoft.Win32;

[assembly: AssemblyTitle("AuCl0ud • tML 1.4.6.2 本地安装器")]
[assembly: AssemblyVersion("1.4.6.2")]
[assembly: AssemblyInformationalVersion("1.4.6.2-r1")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal sealed partial class Installer
{
    const string Revision = "1484abc4da402777f739f8e34e0b44fa2770c002";
    const string VersionName = "1.4.6.2";
    const string Release = "1.4.6.2-r1";
    const string App = "AuCl0ud · tML 1.4.6.2";
    readonly string root, gameOption, cache, log, current;
    readonly bool noShortcut, privateSdk;
    readonly object logLock = new object();
    string work, sdk, host;
    public Action<int,string> Report = delegate { };
    static readonly Encoding Utf8 = new UTF8Encoding(false);

    static string PathIn(string dir, string relative)
    {
        string prefix = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        if (Path.IsPathRooted(relative) || relative.Contains(":") || relative.Split('/','\\').Any(x => x==".." || x=="." || x.EndsWith(".") || x.EndsWith(" ")))
            throw new InvalidDataException("文件路径无效：" + relative);
        string path = Path.GetFullPath(Path.Combine(dir,relative));
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(relative);
        return path;
    }

    string Option(string[] args, string key)
    {
        int i = Array.IndexOf(args,key);
        if (i<0) return null;
        if (i+1>=args.Length || !Path.IsPathRooted(args[i+1])) throw new ArgumentException(key+" 需要绝对路径");
        return Path.GetFullPath(args[i+1]);
    }
    Installer(string[] args)
    {
        root = Option(args,"--root") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AuCl0ud","TML1462");
        gameOption = Option(args,"--game");
        noShortcut = args.Contains("--no-shortcut");
        privateSdk = args.Contains("--private-sdk");
        cache = Path.Combine(root,"cache");
        log = Path.Combine(root,"install.log");
        current = Path.Combine(root,Release);
        Directory.CreateDirectory(root);
    }
    void Write(string text)
    {
        lock (logLock) {
            File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss ") + text + Environment.NewLine,Utf8);
        }
    }
    void Stage(int step,string text)
    {
        Write(text);
        Report(step,text);
    }
    static string ReadPathValue(string key,string name)
    {
        return Registry.GetValue(key,name,null) as string;
    }
    static IEnumerable<string> Libraries(string steam)
    {
        yield return steam;
        foreach (string sub in new[]{@"steamapps\libraryfolders.vdf",@"config\libraryfolders.vdf"}) {
            var file = Path.Combine(steam,sub);
            if(!File.Exists(file)) continue;
            foreach(Match match in Regex.Matches(File.ReadAllText(file), @"(?im)^\s*""(?:path|\d+)""\s*""([^""]+)""")) {
                var path = match.Groups[1].Value.Replace(@"\\",@"\");
                if(Path.IsPathRooted(path)) yield return path;
            }
        }
    }
    static IEnumerable<string> SteamGames()
    {
        var roots = new[]{
            ReadPathValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"),
            ReadPathValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"),
            ReadPathValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam","InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam")
        };
        foreach(var lib in roots.Where(Directory.Exists).SelectMany(Libraries).Distinct(StringComparer.OrdinalIgnoreCase)) {
            var manifest = Path.Combine(lib,@"steamapps\appmanifest_105600.acf");
            if(!File.Exists(manifest)) continue;
            var match = Regex.Match(File.ReadAllText(manifest),@"(?im)^\s*""installdir""\s*""([^""/\\:]+)""");
            if(match.Success && match.Groups[1].Value!=".." && match.Groups[1].Value!=".")
                yield return Path.GetFullPath(Path.Combine(lib,@"steamapps\common",match.Groups[1].Value));
        }
        var reg = ReadPathValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 105600","InstallLocation");
        if(Directory.Exists(reg)) yield return reg;
    }
    string FindGame()
    {
        string reason="未找到 Steam 版 Terraria，请先在 Steam 中安装并运行一次。";
        foreach(var dir in (gameOption==null ? SteamGames() : new[]{gameOption})) {
            string exe=Path.Combine(dir,"Terraria.exe"), server=Path.Combine(dir,"TerrariaServer.exe");
            if(!File.Exists(exe)) { reason="找不到 Terraria.exe，请检查 Steam 安装目录。"; continue; }
            string version = AssemblyName.GetAssemblyName(exe).Version.ToString();
            if(version!=VersionName) {reason="检测到 Terraria "+version+"，此工具仅支持 "+VersionName+"。";continue;}
            if(!File.Exists(server) || AssemblyName.GetAssemblyName(server).Version.ToString()!=VersionName ||
                !File.Exists(Path.Combine(dir,"OpenNAT.dll")) || !File.Exists(Path.Combine(dir,"steam_api.dll")) ||
                !Directory.Exists(Path.Combine(dir,"Content"))) {
                reason="缺少同版本 TerrariaServer.exe 或游戏文件，请在 Steam 验证完整性。";continue;
            }
            return dir;
        }
        throw new InvalidOperationException(reason);
    }

    static string Q(string s) {return "\""+s+"\"";}
    static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant(); }
    static string HashFile(string path, bool use512=false)
    {
        using(var file=File.OpenRead(path))
        using(HashAlgorithm h=use512 ? (HashAlgorithm)SHA512.Create() : SHA256.Create()) return Hex(h.ComputeHash(file));
    }

    static string[] Manifest(string name)
    {
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
            return r.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
    }
    static bool Wanted(string name) {
        return (name=="LICENSE" || name=="TERMS_OF_USE.md" || new[]{"setup/","patches/","tModBuildTasks/","tModCodeAssist/","tModPorter/"}.Any(x=>name.StartsWith(x,StringComparison.Ordinal)))
            && !name.StartsWith("setup/SecretAssets/") && !name.StartsWith("setup/GUI/") && !name.EndsWith("busybox64.exe");
    }
    static void Unpack(string file,string folder,string expected,bool main=false)
    {
        var lines = new List<string>();
        using(var z=ZipFile.OpenRead(file)){
            long total=0;
            foreach(var entry in z.Entries){
                if(entry.Name.Length==0) continue;
                string path=entry.FullName;
                if(expected!=null) {
                    int slash=path.IndexOf('/');
                    if(slash<1) throw new InvalidDataException("源码包格式错误。");
                    path=path.Substring(slash+1);
                    if(main && !Wanted(path)) continue;
                }
                if((total+=entry.Length)>2400000000L) throw new InvalidDataException("压缩包超出预期大小。");
                string target=PathIn(folder,path);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target,false);
                if(expected!=null) lines.Add(path+"\t"+HashFile(target)+"\n");
            }
        }
        if(expected==null) return;
        lines.Sort(StringComparer.Ordinal);
        using(var h=SHA256.Create())
            if(Hex(h.ComputeHash(Utf8.GetBytes(String.Concat(lines))))!=expected)
                throw new InvalidDataException("源码校验失败："+Path.GetFileName(file));
    }
    string Download(string url,string key,string hash=null)
    {
        string dest=PathIn(cache,key);
        if(File.Exists(dest)) {
            if(hash==null || HashFile(dest,hash.Length==128)==hash) return dest;
            File.Delete(dest);
        }
        for(int attempt=1;;attempt++){
            string temp=dest+".part";
            try {
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.Timeout=180000;req.ReadWriteTimeout=90000;
                req.UserAgent="AuCl0ud-TML146-Installer/1";
                req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                using(var res=req.GetResponse())
                using(var input=res.GetResponseStream())
                using(var output=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)) {
                    byte[] buf=new byte[131072];int read;long next=1048576;
                    while((read=input.Read(buf,0,buf.Length))!=0) {
                        output.Write(buf,0,read);
                        if(hash==SdkDigest && output.Position>=next){
                            Report(10,"下载 .NET 10 SDK   "+(output.Position/1048576)+" MB");
                            next+=1048576;
                        }
                        if(output.Position>700000000L)throw new InvalidDataException("下载文件异常。");
                    }
                }
                if(hash!=null && HashFile(temp,hash.Length==128)!=hash) throw new InvalidDataException("下载内容校验失败。");
                File.Move(temp,dest);
                return dest;
            } catch(Exception e) {
                Write(url+"  "+e.Message);
                if(File.Exists(temp))File.Delete(temp);
                if(attempt>=4)throw new IOException("无法下载或校验 "+new Uri(url).Host+" 的文件，请检查网络后重试。",e);
                Thread.Sleep(attempt*1300);
            }
        }
    }
    void Sources()
    {
        var rows=Manifest("sources.lock");
        int n=0;
        Parallel.ForEach(rows,new ParallelOptions{MaxDegreeOfParallelism=4},line=>{
            var a=line.Split(' ');
            Download("https://codeload.github.com/"+a[0]+"/zip/"+a[1],a[1]+".zip");
            int i=Interlocked.Increment(ref n);
            Report(18+i,"获取 tML 与构建组件   "+i+" / "+rows.Length);
        });
        foreach(string line in rows) {
            var a=line.Split(' ');
            string path=PathIn(cache,a[1]+".zip");
            try { Unpack(path,a[2]=="." ? work : PathIn(work,a[2]),a[3],a[2]=="."); }
            catch(InvalidDataException){ File.Delete(path);throw; }
        }
        Stage(28,"校验并应用 1.4.6.2 适配文件");
        var changes=Manifest("port.lock");
        n=0;
        Parallel.ForEach(changes,new ParallelOptions{MaxDegreeOfParallelism=5},line=>{
            var a=line.Split(new[]{' '},3);
            string rel=a[a.Length-1],path=PathIn(work,rel);
            if(a[0]=="D")File.Delete(path);
            else{
                var blob=Download("https://raw.githubusercontent.com/AuCl0ud/tModLoader/"+Revision+"/"+rel,a[1]+".bin",a[1]);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(blob,path,true);
            }
            int i=Interlocked.Increment(ref n);
            Report(28+16*i/changes.Length,"应用适配文件   "+i+" / "+changes.Length);
        });
    }

    const string PrivateSdk="10.0.405";
    const string SdkDigest="0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282";
    static bool CheckSdk(string dir,out string chosen)
    {
        chosen=null;
        if(String.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir,"dotnet.exe")) || !Directory.Exists(Path.Combine(dir,"sdk"))) return false;
        var versions=Directory.GetDirectories(Path.Combine(dir,"sdk"),"10.0.*").Select(Path.GetFileName)
            .Where(s=>Regex.IsMatch(s,@"^10\.0\.\d+$")).Select(s=>new Version(s)).OrderByDescending(v=>v).ToArray();
        if(versions.Length==0 || !Directory.Exists(Path.Combine(dir,"shared","Microsoft.NETCore.App")) ||
            Directory.GetDirectories(Path.Combine(dir,"shared","Microsoft.NETCore.App"),"10.0.*").Length==0) return false;
        chosen=versions[0].ToString();return true;
    }
    void MoveIntoPlace(string source,string destination)
    {
        for(int attempt=0;;attempt++){
            try {Directory.Move(source,destination);return;}
            catch(IOException) {
                if(attempt>=20 || Directory.Exists(destination) || !Directory.Exists(source))throw;
            }
            catch(UnauthorizedAccessException) {
                if(attempt>=20 || Directory.Exists(destination) || !Directory.Exists(source))throw;
            }
            Write("等待 Windows 释放文件夹："+source);
            Thread.Sleep(1000);
        }
    }
    void Sdk()
    {
        string privatePath=Path.Combine(root,"sdk-"+PrivateSdk);
        string[] dirs={privatePath,Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"),
            Environment.GetEnvironmentVariable("DOTNET_ROOT"),
            ReadPathValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\dotnet\Setup\InstalledVersions\x64","InstallLocation"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".dotnet")};
        string dir=(privateSdk ? new[]{privatePath} : dirs).FirstOrDefault(d=>CheckSdk(d,out sdk));
        if(dir==null) {
            Stage(10,"下载 .NET 10 SDK");
            string file=Download("https://builds.dotnet.microsoft.com/dotnet/Sdk/"+PrivateSdk+"/dotnet-sdk-"+PrivateSdk+"-win-x64.zip",
                "sdk-"+PrivateSdk+".zip",SdkDigest);
            Stage(15,"解压 .NET SDK");
            string tmp=Path.Combine(work,"sdk-download");
            Unpack(file,tmp,null);
            if(!CheckSdk(tmp,out sdk) || sdk!=PrivateSdk)throw new InvalidDataException("SDK 安装文件不完整。");
            MoveIntoPlace(tmp,privatePath);dir=privatePath;
        }
        host=Path.Combine(dir,"dotnet.exe");
        Write("SDK "+sdk+" "+host);
    }
    static ProcessStartInfo Dotnet(string path,string arguments,string dir)
    {
        var p=new ProcessStartInfo(path,arguments){WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true};
        string bin=Path.GetDirectoryName(path);
        p.EnvironmentVariables["DOTNET_ROOT"]=bin;
        p.EnvironmentVariables["DOTNET_ROOT_X64"]=bin;
        p.EnvironmentVariables["PATH"]=bin+";"+p.EnvironmentVariables["PATH"];
        p.EnvironmentVariables["DOTNET_NOLOGO"]="1";
        p.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";
        return p;
    }
    void Run(string args,string logfile)
    {
        Write("dotnet "+args);
        var p=Dotnet(host,args,work);
        p.EnvironmentVariables["HEAD_SHA"]=Revision;
        p.EnvironmentVariables["GITHUB_HEAD_REF"]="port-1.4.6.2";
        p.EnvironmentVariables["DOTNET_CLI_UI_LANGUAGE"]="en-US";
        p.EnvironmentVariables["DOTNET_CLI_USE_MSBUILD_SERVER"]="0";
        p.EnvironmentVariables["MSBUILDDISABLENODEREUSE"]="1";
        p.EnvironmentVariables["UseSharedCompilation"]="false";
        p.EnvironmentVariables["DOTNET_PROCESSOR_COUNT"]=Math.Min(Environment.ProcessorCount,12).ToString();
        p.EnvironmentVariables["NuGetAudit"]="false";
        p.RedirectStandardOutput=p.RedirectStandardError=true;
        p.StandardOutputEncoding=p.StandardErrorEncoding=Encoding.UTF8;
        using(var stream=new StreamWriter(Path.Combine(root,logfile),false,Utf8))
        using(var proc=new Process{StartInfo=p}){
            int lines=0;
            DataReceivedEventHandler append=(sender,evt)=>{
                string line=evt.Data;
                if(line==null)return;
                lock(stream) {
                    stream.WriteLine(line);
                    if(++lines%80==0){
                        stream.Flush();
                        if(logfile=="setup.log") {
                            if(line.Contains("Decompiling:") || line.Contains("Formatting:"))
                                Report(Math.Min(65,47+lines/300),"生成本地源码");
                            if(line.Contains("Patching:") || line.Contains("Copying:"))
                                Report(70,"应用补丁");
                        }
                    }
                }
            };
            proc.OutputDataReceived+=append;proc.ErrorDataReceived+=append;
            proc.Start();proc.BeginOutputReadLine();proc.BeginErrorReadLine();proc.WaitForExit();
            if(proc.ExitCode!=0) throw new InvalidOperationException("构建失败（"+proc.ExitCode+"）。请检查网络、磁盘空间和 "+logfile+"。");
        }
    }
    string Saves {
        get {
            string docs=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(String.IsNullOrEmpty(docs)) throw new DirectoryNotFoundException("找不到 Windows 文档目录。");
            return Path.Combine(docs,"My Games","tModLoader-1.4.6.2");
        }
    }
    string Launcher {get{return Path.Combine(current,"Play-TML146.exe");}}
    string GameDll {get{return Path.Combine(current,"Game","tModLoader.dll");}}
    bool Ready()
    {
        var marker=Path.Combine(current,"installed.txt");
        if(!File.Exists(marker) || !File.Exists(Launcher) || !File.Exists(GameDll)) return false;
        var lines=File.ReadAllLines(marker);
        return lines.Length==3 && lines[0]==Revision && File.Exists(lines[1]) && HashFile(GameDll)==lines[2];
    }
    void Build(string game)
    {
        string input=Path.Combine(work,"original");
        Directory.CreateDirectory(input);
        foreach(string file in new[]{"Terraria.exe","TerrariaServer.exe","OpenNAT.dll","steam_api.dll"})
            File.Copy(Path.Combine(game,file),Path.Combine(input,file));
        string output=Path.Combine(work,"product");
        string bin=Path.Combine(output,"Game");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(work,"global.json"),"{\"sdk\":{\"version\":\""+sdk+"\",\"rollForward\":\"disable\"}}",Utf8);
        File.WriteAllText(Path.Combine(work,"NuGet.Config"),
          "<configuration><packageSources><clear/><add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" /></packageSources></configuration>",Utf8);
        Stage(46,"准备本地源码");
        Run("run --project setup/CLI/Setup.CLI.csproj -c Release -p:WarningLevel=0 -v q -- setup --terraria-steam-dir "+Q(input)+
            " --tml-dev-steam-dir "+Q(bin)+" --patch-mode EXACT --no-prompts --plain-progress","setup.log");
        Stage(76,"编译 tModLoader");
        Run("build src/tModLoader/Terraria/Terraria.csproj -c Release -clp:ErrorsOnly -p:WarningLevel=0","build.log");
        Stage(93,"校验本地安装文件");
        foreach(string file in new[]{"tModLoader.dll","tModLoader.deps.json","tModLoader.runtimeconfig.json","tModLoader.runtimeconfig.dev.json"})
            if(!File.Exists(Path.Combine(bin,file)))throw new InvalidDataException("未生成 "+file);
        string dll=Path.Combine(bin,"tModLoader.dll");
        if(!FileVersionInfo.GetVersionInfo(dll).ProductVersion.Contains(Revision) ||
           Directory.GetFiles(bin,"*.tmod",SearchOption.AllDirectories).Length!=0)
            throw new InvalidDataException("构建产物与指定版本不符。");
        foreach(string file in new[]{"LICENSE","TERMS_OF_USE.md"})File.Copy(Path.Combine(work,file),Path.Combine(output,file));
        File.Copy(Application.ExecutablePath,Path.Combine(output,"Play-TML146.exe"));
        File.WriteAllLines(Path.Combine(output,"installed.txt"),new[]{Revision,host,HashFile(dll)},Utf8);
        MoveIntoPlace(output,current);
    }
    void Shortcut()
    {
        Directory.CreateDirectory(Path.Combine(Saves,"Mods"));
        Directory.CreateDirectory(Path.Combine(Saves,"Workshop"));
        string config=Path.Combine(Saves,"config.json");
        if(!File.Exists(config))File.WriteAllText(config,"{\"Language\":\"zh-Hans\"}",Utf8);
        if(noShortcut)return;
        try{
            string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if(!Directory.Exists(desktop))throw new DirectoryNotFoundException("桌面目录不可用");
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            string path=Path.Combine(desktop,"tML 1.4.6.2 (AuCl0ud).lnk");
            dynamic lnk=shell.CreateShortcut(path);
            if(File.Exists(path) && !String.Equals((string)lnk.TargetPath,Launcher,StringComparison.OrdinalIgnoreCase))
                throw new IOException("桌面已存在同名快捷方式");
            lnk.TargetPath=Launcher;lnk.WorkingDirectory=current;lnk.Description=App;lnk.Save();
        }catch(Exception e){Write("Shortcut: "+e.Message);shortcutFailed=true;}
    }
    bool shortcutFailed;
    void Install()
    {
        using(var gate=new FileStream(Path.Combine(root,"install.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
            Stage(2,"检查 Steam 游戏库与本机版本");
            var game=FindGame();
            Write("Terraria "+VersionName+" "+game);
            Report(6,"已找到 Terraria");
            if(Ready()){
                Shortcut();Stage(100,shortcutFailed ? "已安装，请从目录启动" : "已安装");return;
            }
            if(Directory.Exists(current))throw new IOException("现有安装不完整。请先备份并移走 "+current+" 文件夹。");
            if(new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace<5L*1024*1024*1024)
                throw new IOException("安装盘需要至少 5 GB 可用空间。");
            Directory.CreateDirectory(cache);
            work=PathIn(root,"w-"+Guid.NewGuid().ToString("N").Substring(0,10));
            if(Directory.Exists(work))throw new IOException("临时目录冲突，请重试。");
            Directory.CreateDirectory(work);
            try{
                Stage(8,"正在检查 .NET 10 SDK");
                Sdk();
                Stage(18,"正在下载并校验固定版本源码");
                Sources();Build(game);
            } finally {
                try{
                    if(Path.GetDirectoryName(work)==Path.GetFullPath(root).TrimEnd('\\') &&
                        Regex.IsMatch(Path.GetFileName(work),@"^w-[0-9a-f]{10}$") &&
                        (File.GetAttributes(work)&FileAttributes.ReparsePoint)==0)
                        Directory.Delete(work,true);
                }catch(Exception e){Write("保留临时目录："+work+" "+e.Message);}
            }
            Shortcut();
            Stage(100,shortcutFailed ? "已安装，请从目录启动" : "安装完成");
        }
    }
    void Play()
    {
        if(!Ready())throw new IOException("未检测到完整安装，请重新运行安装器。");
        string exe=File.ReadAllLines(Path.Combine(current,"installed.txt"))[1];
        var launch=Dotnet(exe,"tModLoader.dll -tmlsavedirectory "+Q(Saves)+" -steamworkshopfolder "+Q(Path.Combine(Saves,"Workshop")),Path.GetDirectoryName(GameDll));
        Process.Start(launch);
    }

    void Window()
    {
        var form=new Form{
            Text="AuCl0ud · 非官方安装器",StartPosition=FormStartPosition.CenterScreen,
            FormBorderStyle=FormBorderStyle.FixedSingle,MaximizeBox=false,
            AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            ClientSize=new Size(520,242),BackColor=Color.FromArgb(246,248,250),
            Font=new Font("Microsoft YaHei UI",10F)
        };
        var navy=Color.FromArgb(25,43,59);
        var teal=Color.FromArgb(0,109,97);
        var banner=new Label{Text="tModLoader  1.4.6.2",Location=new Point(20,14),Size=new Size(475,39),
            ForeColor=navy,Font=new Font("Segoe UI",18,FontStyle.Bold)};
        var path=new Label{Text=root,AutoEllipsis=true,Location=new Point(23,57),Size=new Size(472,24),ForeColor=Color.DimGray};
        var stage=new Label{Text="准备就绪",AutoEllipsis=true,Location=new Point(23,100),Size=new Size(405,25),ForeColor=teal};
        var pct=new Label{Text="0%",Location=new Point(439,100),Size=new Size(56,25),TextAlign=ContentAlignment.TopRight,ForeColor=teal};
        var progress=new ProgressBar{Location=new Point(26,130),Size=new Size(468,10)};
        var action=new Button{Text="一键安装",Location=new Point(350,172),Size=new Size(144,44),BackColor=teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        action.FlatAppearance.BorderSize=0;
        var folder=new Button{Text="打开目录",Location=new Point(26,172),Size=new Size(124,44),FlatStyle=FlatStyle.Flat,ForeColor=navy,Cursor=Cursors.Hand};
        folder.FlatAppearance.BorderColor=Color.LightGray;
        folder.Click+=(s,e)=>Process.Start("explorer.exe",Q(root));
        bool busy=false,done=false;
        Report=(v,msg)=>form.BeginInvoke(new Action(()=>{
            if(v<progress.Value)return;
            progress.Value=v;stage.Text=msg;pct.Text=v+"%";
        }));
        action.Click+=async (s,e)=>{
            if(busy)return;
            if(done){
                try{Play();form.Close();}catch(Exception ex){MessageBox.Show(form,ex.Message,App);}
                return;
            }
            busy=true;action.Enabled=false;action.Text="安装中…";progress.Value=0;
            try{
                await Task.Run((Action)Install);
                done=true;action.Text="启动游戏";
            }catch(Exception ex){
                ShowFailure(ex,form);action.Text="重试";stage.Text="安装未完成";
            }finally{busy=false;action.Enabled=true;}
        };
        form.FormClosing+=(s,e)=>{if(busy && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;MessageBox.Show(form,"安装正在进行中，请等待当前任务结束。",App);}};
        form.Controls.AddRange(new Control[]{banner,stage,pct,progress,path,action,folder});form.AcceptButton=action;
        Application.Run(form);
    }
    void ShowFailure(Exception e, Form form)
    {
        try{Write(e.ToString());}catch(IOException){}
        var error=e as AggregateException;
        if(error!=null)e=error.Flatten().InnerExceptions[0];
        if(form!=null) MessageBox.Show(form,e.Message+"\n\n日志："+log,App,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }
    [STAThread]
    static int Main(string[] args)
    {
        bool quiet=args.Contains("--install") || args.Contains("--check");
        Installer instance=null;
        try{
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit=12;
            bool installed=String.Equals(Path.GetFileName(Application.ExecutablePath),"Play-TML146.exe",StringComparison.OrdinalIgnoreCase);
            if(installed) args=new[]{"--root",Directory.GetParent(Application.StartupPath).FullName,"--play"};
            instance=new Installer(args);
            if(args.Contains("--check"))instance.Write("Detected: "+instance.FindGame());
            else if(args.Contains("--install"))instance.Install();
            else if(args.Contains("--play"))instance.Play();
            else{
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                instance.Window();
            }
            return 0;
        } catch(Exception e) {
            if(instance!=null)instance.ShowFailure(e,null);
            if(!quiet)MessageBox.Show(e.Message,App,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}

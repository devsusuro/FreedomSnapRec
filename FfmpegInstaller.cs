using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
namespace FreedomSnapRec;

// Validate a staged build, then replace the FFmpeg files in the default tools directory.
internal static class FfmpegInstaller
{
    const string RepositoryPage="https://github.com/FFmpeg-Builds/FFmpeg-Builds";
    internal const string ReleasePage=RepositoryPage+"/releases/tag/latest";
    // GitHub retains the repository ID across renames and transfers.
    internal const string ReleaseApi="https://api.github.com/repositories/292087234/releases/tags/latest";
    internal const string ChecksumsUrl=RepositoryPage+"/releases/download/latest/checksums.sha256";
    internal sealed record Asset(string Name,string Url,string Digest)
    {
        internal string Branch=>Name[(Name.LastIndexOf('-')+1)..^4];
    }
    static readonly System.Text.RegularExpressions.Regex BuildName=new(
        @"\Affmpeg-n(?<version>[0-9]+\.[0-9]+(?:\.[0-9]+)?)-latest-win64-gpl(?<shared>-shared)?-\k<version>\.zip\z",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));

    internal static Asset SelectAsset(string json,bool shared)
    {
        using var doc=JsonDocument.Parse(json);
        var release=doc.RootElement;
        if(release.ValueKind!=JsonValueKind.Object||StringProperty(release,"tag_name")!="latest"||
            !TryGitHubUri(StringProperty(release,"html_url"),out var page)||
            page.AbsolutePath.Split('/') is not ["",var owner,var repo,"releases","tag","latest"]||
            owner.Length==0||repo.Length==0||!release.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array)
            throw new IOException(L.T("ffsetup.assetMissing"));

        string path=$"/{owner}/{repo}/releases/download/latest/";
        Version? best=null;
        Asset? selected=null;
        foreach(var asset in assets.EnumerateArray())
        {
            if(asset.ValueKind!=JsonValueKind.Object||StringProperty(asset,"name") is not string name)continue;
            var match=BuildName.Match(name);
            if(!match.Success||match.Groups["shared"].Success!=shared||
                !Version.TryParse(match.Groups["version"].Value,out var version)||version<=best)continue;
            if(!TryGitHubUri(StringProperty(asset,"browser_download_url"),out var uri)||
                !uri.AbsolutePath.StartsWith(path,StringComparison.OrdinalIgnoreCase)||uri.AbsolutePath[path.Length..]!=name)continue;
            best=version;
            selected=new(name,uri.AbsoluteUri,StringProperty(asset,"digest")??"");
        }
        if(selected is null)throw new IOException(L.T("ffsetup.assetMissing"));
        if(!ValidDigest(selected.Digest))throw new IOException(L.T("ffsetup.hash"));
        return selected;
    }
    static bool ValidDigest(string digest)=>digest.Length==71&&digest.StartsWith("sha256:",StringComparison.Ordinal)&&
        digest.AsSpan(7).IndexOfAnyExcept("0123456789abcdefABCDEF")<0;

    // The release also publishes a list of filenames and SHA-256 values.
    // Never use an arbitrary URL from the checksum file.
    internal static string ReleaseFromChecksums(string text)
    {
        var assets=new List<object>();
        using var lines=new StringReader(text);
        while(lines.ReadLine() is string line)
        {
            if(line.Length<67||line[64]!=' '||line[65] is not (' ' or '*'))continue;
            string name=line[66..];
            if(!BuildName.IsMatch(name))continue;
            assets.Add(new{name,browser_download_url=RepositoryPage+"/releases/download/latest/"+name,digest="sha256:"+line[..64]});
        }
        return JsonSerializer.Serialize(new{tag_name="latest",html_url=ReleasePage,assets});
    }
    static string? StringProperty(JsonElement element,string key)=>
        element.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
    static bool TryGitHubUri(string? value,[System.Diagnostics.CodeAnalysis.NotNullWhen(true)]out Uri? uri)=>
        Uri.TryCreate(value,UriKind.Absolute,out uri)&&uri.Scheme==Uri.UriSchemeHttps&&uri.Host=="github.com"&&
        uri.IsDefaultPort&&uri.UserInfo.Length==0&&uri.Query.Length==0&&uri.Fragment.Length==0;
    internal static bool Missing(Settings settings)=>!File.Exists(ToolPaths.For(settings,"ffmpeg.exe"))||!File.Exists(ToolPaths.For(settings,"ffprobe.exe"));
    static HttpClient Client()
    {
        var client=new HttpClient{Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FreedomSnapRec/"+AppVersion.Display);
        return client;
    }
    internal static async Task<string?> ReadReleaseAsync(CancellationToken token)
    {
        using var client=Client();
        async Task<string?> Fetch(string url)
        {
            using var lookup=CancellationTokenSource.CreateLinkedTokenSource(token);
            lookup.CancelAfter(TimeSpan.FromSeconds(20));
            try{return await client.GetStringAsync(url,lookup.Token).ConfigureAwait(false);}
            catch(Exception error)when(!token.IsCancellationRequested&&(error is HttpRequestException or OperationCanceledException)){return null;}
        }
        if(await Fetch(ReleaseApi).ConfigureAwait(false) is string json)
        {
            try
            {
                using var doc=JsonDocument.Parse(json);
                if(doc.RootElement.ValueKind==JsonValueKind.Object&&doc.RootElement.TryGetProperty("assets",out var files)&&
                    files.ValueKind==JsonValueKind.Array&&files.GetArrayLength()>0)return json;
            }
            catch(JsonException){ }
        }
        token.ThrowIfCancellationRequested();
        return await Fetch(ChecksumsUrl).ConfigureAwait(false) is string list?ReleaseFromChecksums(list):null;
    }
    internal static async Task<string> InstallAsync(bool shared,string toolsRoot,IProgress<string>? progress,CancellationToken cancellation,Task<string?>? releaseLookup=null)
    {
        string temporary=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-ffmpeg-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromMinutes(20));var token=timeout.Token;
        try
        {
            using var client=Client();progress?.Report(L.T("ffsetup.resolving"));
            string? release=await (releaseLookup??ReadReleaseAsync(token)).WaitAsync(token).ConfigureAwait(false);
            if(release is null)throw new IOException(L.T("ffsetup.lookupFailed"));
            var asset=SelectAsset(release,shared);
            string archive=Path.Combine(temporary,"download.zip");
            using(var response=await client.GetAsync(asset.Url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();long? length=response.Content.Headers.ContentLength;
                if(length>512L*1024*1024)throw new IOException(L.T("ffsetup.tooLarge"));
                await using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var output=new FileStream(archive,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
                byte[] buffer=new byte[131072];long total=0;var report=Stopwatch.StartNew();
                while(true)
                {
                    int count=await input.ReadAsync(buffer,token).ConfigureAwait(false);if(count==0)break;
                    total+=count;if(total>512L*1024*1024)throw new IOException(L.T("ffsetup.tooLarge"));
                    await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
                    if(report.ElapsedMilliseconds>=200){progress?.Report(L.T("ffsetup.progress",(total/1048576d).ToString("F1"),length.HasValue?(length.Value/1048576d).ToString("F1"):"?"));report.Restart();}
                }
                if(length.HasValue&&length.Value!=total)throw new IOException(L.T("ffsetup.incomplete"));
            }
            await VerifyDigestAsync(archive,asset.Digest,token).ConfigureAwait(false);
            progress?.Report(L.T("ffsetup.extracting"));string extracted=Path.Combine(temporary,"extracted");
            await Task.Run(()=>ExtractArchive(archive,extracted,token),token).ConfigureAwait(false);
            string[] candidates=Directory.GetFiles(extracted,"ffmpeg.exe",SearchOption.AllDirectories);
            if(candidates.Length!=1)throw new IOException(L.T("ffsetup.invalid"));
            string bin=Path.GetDirectoryName(candidates[0])!;
            progress?.Report(L.T("ffsetup.checking"));
            string manifest=JsonSerializer.Serialize(new{asset.Name,asset.Url,asset.Digest,InstalledUtc=DateTime.UtcNow},new JsonSerializerOptions{WriteIndented=true});
            return await InstallPackageInToolsAsync(bin,toolsRoot,manifest,token).ConfigureAwait(false);
        }
        finally{DeleteOwnedDirectory(temporary,Path.GetTempPath(),"FreedomSnapRec-ffmpeg-");}
    }
    internal static async Task VerifyDigestAsync(string path,string? digest,CancellationToken token)
    {
        if(digest is null||!ValidDigest(digest))throw new IOException(L.T("ffsetup.hash"));
        await using var file=File.OpenRead(path);string actual=Convert.ToHexString(await SHA256.HashDataAsync(file,token).ConfigureAwait(false));
        if(!actual.Equals(digest[7..],StringComparison.OrdinalIgnoreCase))throw new IOException(L.T("ffsetup.hash"));
    }
    internal static void ExtractArchive(string archive,string destination,CancellationToken token)
    {
        string root=Path.GetFullPath(destination)+Path.DirectorySeparatorChar;Directory.CreateDirectory(root);
        using var zip=ZipFile.OpenRead(archive);long total=0;if(zip.Entries.Count>20000)throw new IOException(L.T("ffsetup.tooLarge"));
        foreach(var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();total+=entry.Length;if(total>2L*1024*1024*1024)throw new IOException(L.T("ffsetup.tooLarge"));
            string name=entry.FullName.Replace('\\','/');string path=Path.GetFullPath(Path.Combine(root,name));
            if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase)||name.Contains(':')||((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException(L.T("ffsetup.invalid"));
            if(name.EndsWith('/')){Directory.CreateDirectory(path);continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var input=entry.Open();using var output=new FileStream(path,FileMode.CreateNew);byte[] buffer=new byte[131072];long copied=0;
            while(true){token.ThrowIfCancellationRequested();int count=input.Read(buffer);if(count==0)break;copied+=count;if(copied>entry.Length)throw new IOException(L.T("ffsetup.invalid"));output.Write(buffer,0,count);}
            if(copied!=entry.Length)throw new IOException(L.T("ffsetup.incomplete"));
        }
    }
    internal const string ManifestName="FreedomSnapRec-download.json";
    const string LicenseName="FFmpeg-LICENSE.txt";

    static bool IsRuntimeFile(string name)=>
        name.Equals("ffmpeg.exe",StringComparison.OrdinalIgnoreCase)||
        name.Equals("ffprobe.exe",StringComparison.OrdinalIgnoreCase)||
        name.Equals("ffplay.exe",StringComparison.OrdinalIgnoreCase)||
        System.Text.RegularExpressions.Regex.IsMatch(name,@"\A(?:avcodec|avdevice|avfilter|avformat|avutil|swresample|swscale)-\d+\.dll\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static bool IsReparsePoint(string path)=>(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;

    internal static async Task<string> InstallPackageInToolsAsync(string bin,string toolsRoot,string manifest,CancellationToken token)
    {
        string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(toolsRoot));
        Directory.CreateDirectory(root);
        if(IsReparsePoint(root))throw new IOException(L.T("ffsetup.linkedTools"));
        using var installationLock=new FileStream(Path.Combine(root,".ffmpeg-install.lock"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
        string pending=Path.Combine(root,".ffmpeg-install-"+Guid.NewGuid().ToString("N"));
        string next=Path.Combine(pending,"next"),backup=Path.Combine(pending,"previous");
        var replaced=new List<string>();
        var inserted=new List<string>();
        bool keepBackup=false;
        try
        {
            Directory.CreateDirectory(next);
            Directory.CreateDirectory(backup);
            foreach(var file in Directory.EnumerateFiles(bin).Where(file=>IsRuntimeFile(Path.GetFileName(file))))
            {
                token.ThrowIfCancellationRequested();
                if(IsReparsePoint(file))throw new IOException(L.T("ffsetup.invalid"));
                File.Copy(file,Path.Combine(next,Path.GetFileName(file)));
            }
            File.Copy(Path.Combine(Path.GetDirectoryName(bin)!,"LICENSE.txt"),Path.Combine(next,LicenseName));
            File.WriteAllText(Path.Combine(next,ManifestName),manifest);
            await ValidateAsync(next,true,token).ConfigureAwait(false);

            var oldFiles=Directory.GetFiles(root).Where(file=>
            {
                string name=Path.GetFileName(file);
                return IsRuntimeFile(name)||name.Equals(ManifestName,StringComparison.OrdinalIgnoreCase)||name.Equals(LicenseName,StringComparison.OrdinalIgnoreCase);
            }).ToArray();
            token.ThrowIfCancellationRequested();
            foreach(var path in oldFiles)
            {
                if(IsReparsePoint(path))throw new IOException(L.T("ffsetup.linkedTools"));
                string name=Path.GetFileName(path);
                File.Move(path,Path.Combine(backup,name));replaced.Add(name);
            }
            foreach(var path in Directory.EnumerateFiles(next))
            {
                string name=Path.GetFileName(path);
                File.Move(path,Path.Combine(root,name));inserted.Add(name);
            }
            await ValidateAsync(root,true,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return root;
        }
        catch
        {
            try
            {
                foreach(var name in inserted)File.Delete(Path.Combine(root,name));
                foreach(var name in replaced)File.Move(Path.Combine(backup,name),Path.Combine(root,name));
            }
            catch(Exception error)when(error is IOException or UnauthorizedAccessException)
            {
                keepBackup=true;
                throw new IOException(L.T("ffsetup.rollbackFailed",backup),error);
            }
            throw;
        }
        finally{if(!keepBackup)DeleteOwnedDirectory(pending,root,".ffmpeg-install-");}
    }

    static void DeleteOwnedDirectory(string path,string parent,string prefix)
    {
        string full=Path.GetFullPath(path),root=Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar);
        if(Path.GetDirectoryName(full)!=root||!Path.GetFileName(full).StartsWith(prefix,StringComparison.Ordinal))return;
        try{if(Directory.Exists(full))Directory.Delete(full,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){Debug.WriteLine(e);}
    }
    internal static async Task ValidateAsync(string folder,bool downloaded,CancellationToken token)
    {
        string version=await ProbeAsync(Path.Combine(folder,"ffmpeg.exe"),"-version",token).ConfigureAwait(false);
        if(!version.Contains("ffmpeg version",StringComparison.OrdinalIgnoreCase))throw new IOException(L.T("ffsetup.invalid"));
        string probe=await ProbeAsync(Path.Combine(folder,"ffprobe.exe"),"-version",token).ConfigureAwait(false);
        if(!probe.Contains("ffprobe version",StringComparison.OrdinalIgnoreCase))throw new IOException(L.T("ffsetup.invalid"));
        if(!downloaded)return;
        if(!version.Contains("--enable-gpl")||version.Contains("--enable-nonfree"))throw new IOException(L.T("ffsetup.notGpl"));
        string encoders=await ProbeAsync(Path.Combine(folder,"ffmpeg.exe"),"-hide_banner -encoders",token).ConfigureAwait(false);
        foreach(string name in new[]{"libx264","libx265","libsvtav1","librav1e","libaom-av1","libvpx-vp9","ffv1","utvideo","libopus"})
            if(!encoders.Split('\n').Any(line=>line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault()==name))throw new IOException(L.T("ffsetup.encoderMissing",name));
    }
    static async Task<string> ProbeAsync(string path,string arguments,CancellationToken token)
    {
        if(!File.Exists(path))throw new FileNotFoundException(L.T("ffsetup.invalid"),path);
        using var process=new Process{StartInfo=new ProcessStartInfo(path,arguments){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(path)!}};
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(20));
        process.Start();Task<string> stdout=process.StandardOutput.ReadToEndAsync(),stderr=process.StandardError.ReadToEndAsync();
        try{await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);string result=await stdout.ConfigureAwait(false)+await stderr.ConfigureAwait(false);if(process.ExitCode!=0)throw new IOException(L.T("ffsetup.invalid")+"\n"+result);return result;}
        finally{if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync().ConfigureAwait(false);}await Task.WhenAll(stdout,stderr).ConfigureAwait(false);}
    }
}

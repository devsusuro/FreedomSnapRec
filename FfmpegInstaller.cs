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
    internal static string AssetName(bool shared)=>"ffmpeg-n9.0-latest-win64-gpl"+(shared?"-shared":"")+"-9.0.zip";
    internal static string DownloadUrl(bool shared)=>RepositoryPage+"/releases/download/latest/"+AssetName(shared);
    internal sealed record Asset(string Name,string Url,string? Digest)
    {
        internal string Branch=>Name[(Name.LastIndexOf('-')+1)..^4];
    }
    internal static Asset SelectAsset(string json,bool shared)
    {
        using var doc=JsonDocument.Parse(json);
        var release=doc.RootElement;
        if(release.ValueKind!=JsonValueKind.Object||StringProperty(release,"tag_name")!="latest"||
            !TryGitHubUri(StringProperty(release,"html_url"),out var page)||
            page.AbsolutePath.Split('/') is not ["",var owner,var repo,"releases","tag","latest"]||
            owner.Length==0||repo.Length==0||!release.TryGetProperty("assets",out var assets)||assets.ValueKind!=JsonValueKind.Array)
            throw new IOException(L.T("ffsetup.assetMissing"));

        string name=AssetName(shared); // Follow the tested 9.0 release branch.
        string path=$"/{owner}/{repo}/releases/download/latest/";
        foreach(var asset in assets.EnumerateArray())
        {
            if(asset.ValueKind!=JsonValueKind.Object||StringProperty(asset,"name")!=name)continue;
            if(TryGitHubUri(StringProperty(asset,"browser_download_url"),out var uri)&&
                uri.AbsolutePath.StartsWith(path,StringComparison.OrdinalIgnoreCase)&&uri.AbsolutePath[path.Length..]==name)
                return new(name,uri.AbsoluteUri,StringProperty(asset,"digest"));
        }
        throw new IOException(L.T("ffsetup.assetMissing"));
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
        using var lookup=CancellationTokenSource.CreateLinkedTokenSource(token);lookup.CancelAfter(TimeSpan.FromSeconds(20));
        try{return await client.GetStringAsync(ReleaseApi,lookup.Token).ConfigureAwait(false);}
        catch(Exception error)when(!token.IsCancellationRequested&&(error is HttpRequestException or OperationCanceledException)){return null;}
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
            // API rate limits do not prevent downloading through the published stable URL.
            var asset=release is null?new Asset(AssetName(shared),DownloadUrl(shared),null):SelectAsset(release,shared);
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
        if(string.IsNullOrEmpty(digest))return;
        if(!digest.StartsWith("sha256:",StringComparison.Ordinal)||digest.Length!=71)throw new IOException(L.T("ffsetup.hash"));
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

    static string? PackageFor(string name)
    {
        foreach(bool shared in new[]{true,false})
        {
            string prefix=shared?"ffmpeg-gpl-shared-":"ffmpeg-gpl-static-";
            if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&name.Length==prefix.Length+8&&name[prefix.Length..].All(Uri.IsHexDigit))
                return AssetName(shared);
        }
        return null;
    }

    // Profiles made by the old updater can still refer to its now-removed bin directory.
    internal static bool IsPreviousToolsPath(string path,string toolsRoot)
    {
        string relative=Path.TrimEndingDirectorySeparator(Path.GetRelativePath(toolsRoot,path));
        string[] parts=relative.Split(Path.DirectorySeparatorChar);
        if(parts.Length!=3||PackageFor(parts[0]) is not string asset)return false;
        return parts[1].Equals(Path.GetFileNameWithoutExtension(asset),StringComparison.OrdinalIgnoreCase)&&
            parts[2].Equals("bin",StringComparison.OrdinalIgnoreCase);
    }

    static bool IsManagedPackage(string path)
    {
        if(PackageFor(Path.GetFileName(path)) is not string asset||IsReparsePoint(path))return false;
        string manifest=Path.Combine(path,ManifestName),distribution=Path.Combine(path,Path.GetFileNameWithoutExtension(asset));
        if(!File.Exists(manifest)||IsReparsePoint(manifest)||!Directory.Exists(distribution)||
            Directory.EnumerateFileSystemEntries(path).Count()!=2)return false;
        try
        {
            using var doc=JsonDocument.Parse(File.ReadAllText(manifest));
            if(doc.RootElement.ValueKind!=JsonValueKind.Object||StringProperty(doc.RootElement,"Name")!=asset)return false;
            var dirs=new Stack<string>();dirs.Push(distribution);
            while(dirs.TryPop(out var folder))
            {
                if(IsReparsePoint(folder))return false;
                foreach(var file in Directory.EnumerateFiles(folder))if(IsReparsePoint(file))return false;
                foreach(var subfolder in Directory.EnumerateDirectories(folder))dirs.Push(subfolder);
            }
            return true;
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException){return false;}
    }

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
        var movedPackages=new List<string>();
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

            var oldPackages=Directory.GetDirectories(root,"ffmpeg-gpl-*").Where(IsManagedPackage).ToArray();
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
            foreach(var path in oldPackages)
            {
                string name=Path.GetFileName(path);
                Directory.Move(path,Path.Combine(backup,name));movedPackages.Add(name);
            }
            return root;
        }
        catch
        {
            try
            {
                foreach(var name in movedPackages)Directory.Move(Path.Combine(backup,name),Path.Combine(root,name));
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

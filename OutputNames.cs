using System.Globalization;
using System.IO.Enumeration;
namespace FreedomSnapRec;
internal sealed class OutputName : IDisposable
{
    readonly FileStream reservation;
    internal string Stem{get;}
    internal string Path{get;}
    internal Func<OutputName>? ReserveReplacement{get;init;}
    internal OutputName(string stem,string extension,FileStream reservation){Stem=stem;Path=stem+extension;this.reservation=reservation;}
    public void Dispose()=>reservation.Dispose();
}

internal sealed class StagedRecordingOutput : IDisposable
{
    readonly OutputName destination;
    readonly FileStream? temporaryHandle;
    bool committed;
    internal string Path { get; }

    internal StagedRecordingOutput(OutputName destination)
    {
        this.destination=destination;
        string folder=System.IO.Path.GetDirectoryName(destination.Path)!;
        Path=System.IO.Path.Combine(folder,$".snaprec-{Guid.NewGuid():N}.partial{System.IO.Path.GetExtension(destination.Path)}");
    }

    internal StagedRecordingOutput(OutputName destination,FileStream ownedFile)
    {
        this.destination=destination;
        temporaryHandle=ownedFile;
        Path=ownedFile.Name;
    }

    internal string Commit()
    {
        temporaryHandle?.Dispose();
        if(!File.Exists(Path)||new FileInfo(Path).Length==0)throw new IOException(L.T("ui.134"));
        if(TryMove(destination.Path))return destination.Path;

        string folder=System.IO.Path.GetDirectoryName(destination.Path)!;
        string stem=System.IO.Path.GetFileName(destination.Stem);
        string extension=System.IO.Path.GetExtension(destination.Path);
        // Keep the original reservation throughout, including while retrying a late collision.
        while(true)
        {
            using var alternate=destination.ReserveReplacement?.Invoke()??OutputNames.ReserveSibling(folder,stem,extension);
            if(TryMove(alternate.Path))return alternate.Path;
        }
    }

    bool TryMove(string target)
    {
        try{File.Move(Path,target,overwrite:false);committed=true;return true;}
        catch(IOException e)when((e.HResult&0xffff) is 80 or 183||File.Exists(target)||Directory.Exists(target)){return false;}
    }

    public void Dispose()
    {
        temporaryHandle?.Dispose();
        if(committed)return;
        try{File.Delete(Path);}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
    }
}

internal static class RecordingTemporaryFiles
{
    internal static string Preserved(string label,IEnumerable<string?> paths)
    {
        string files=string.Join("\n",paths.Where(File.Exists));
        return files.Length==0?"":L.T(label)+files;
    }

    internal static FileStream Create(string folder,string prefix,string suffix)
    {
        while(true)
        {
            string path=Path.Combine(folder,$"{prefix}{Guid.NewGuid():N}{suffix}");
            try{return new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.ReadWrite);}
            catch(IOException error)when((error.HResult&0xffff) is 80 or 183){}
            catch(UnauthorizedAccessException)when(Directory.Exists(path)){}
        }
    }

    internal static string Cleanup(IEnumerable<string> paths)
    {
        List<string>? failures=null;
        foreach(string path in paths)
        {
            if(path.Length==0)continue;
            try{File.Delete(path);}
            catch(Exception error)when(error is IOException or UnauthorizedAccessException)
            {
                (failures??=new()).Add(path);
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
        return failures is null?"":"\n"+L.T("recording.cleanupWarning")+"\n"+string.Join("\n",failures);
    }
}

// Settings snapshots share one counter so recording and background screenshot saves
// reserve numbers from the same sequence.
internal sealed class FileNumberSequence
{
    internal const int MaxDigits=6;
    const long Maximum=999_999;
    readonly object gate=new();
    long next=1;
    int displayDigits=1;
    internal long Next{get{lock(gate)return next;}set{lock(gate){next=value;displayDigits=1;}}}
    internal string NextText
    {
        get{lock(gate)return next.ToString("D"+displayDigits,CultureInfo.InvariantCulture);}
    }

    internal static bool TryParse(string text,out long number)=>
        long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out number)&&text.Length<=MaxDigits;

    internal bool SetStart(string text)
    {
        if(!TryParse(text,out long number))return false;
        lock(gate){next=number;displayDigits=text.Length;}
        return true;
    }

    internal void Load(string text)
    {
        if(!long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out long saved))return;
        lock(gate)
        {
            next=saved%(Maximum+1);
            displayDigits=Math.Min(text.Length,MaxDigits);
        }
    }

    internal OutputName Reserve(int digits,Func<int,int,OutputName?> tryReserve)
    {
        int capacity=OutputNames.NumberCapacity(digits);
        lock(gate)
        {
            long candidate=next;
            int width=displayDigits;
            for(int i=0;i<capacity;i++)
            {
                var name=tryReserve((int)(candidate%capacity),i);
                if(candidate==Maximum){candidate=0;width=MaxDigits;}
                else candidate++;
                if(name is null)continue;
                next=candidate;
                displayDigits=width;
                return name;
            }
        }
        throw new IOException(L.T("names.exhausted"));
    }
}

internal static class OutputNames
{
    static readonly string[] RecordingIntermediates=[".video.source.mkv",".source.mp4",".source.system.wav",
        ".source.mic.wav",".source.audio.mka",".source.audio.wav",RecordingAudioInfo.Suffix,WebcamRecoveryTimeline.Suffix,Hdr10PlusRecovery.Suffix];
    static FileStream? ReserveLock(string path)
    {
        for(int retry=0;;retry++)
        {
            try{return new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);}
            catch(IOException e)when((e.HResult&0xffff) is 32 or 80 or 183||File.Exists(path)||Directory.Exists(path)){return null;}
            catch(UnauthorizedAccessException e)when((e.HResult&0xffff)==5)
            {
                if(File.Exists(path)||Directory.Exists(path))return null;
                // Windows can briefly report access denied for a delete-pending
                // lock. Retry briefly, but never hide a real folder permission error.
                if(retry>=3)throw;
                Thread.Sleep(1);
            }
        }
    }
    internal const string DefaultDateFormat="yyMMdd_HHmmss",DefaultRecordingPrefix="rec",DefaultScreenshotPrefix="scr";
    internal const string DefaultSeparator="_";
    internal static int NumberCapacity(int digits)=>digits switch{3=>1000,4=>10000,5=>100000,6=>1000000,_=>throw new ArgumentOutOfRangeException(nameof(digits))};
    internal static readonly string[] DateFormats={DefaultDateFormat,"yy-MM-dd_HH-mm-ss","yyMMdd_HHmmss_fff","yyMMdd","yy-MM-dd","yyyyMMdd_HHmmss","yyyy-MM-dd_HH-mm-ss","yyyyMMdd_HHmmss_fff","yyyyMMdd","yyyy-MM-dd","None"};
    internal static bool ValidPrefix(string prefix)=>prefix.Length<=64&&prefix.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())<0;
    internal static void ValidateFinalName(string name)
    {
        var device=name.AsSpan();
        int dot=device.IndexOf('.');
        if(dot>=0)device=device[..dot];
        device=device.TrimEnd(' ');
        const StringComparison ignoreCase=StringComparison.OrdinalIgnoreCase;
        if(device.Equals("CON",ignoreCase)||device.Equals("PRN",ignoreCase)||device.Equals("AUX",ignoreCase)||device.Equals("NUL",ignoreCase)||
            device.Equals("CONIN$",ignoreCase)||device.Equals("CONOUT$",ignoreCase)||
            device.Length==4&&(device[..3].Equals("COM",ignoreCase)||device[..3].Equals("LPT",ignoreCase))&&
                device[3] is (>= '1' and <= '9') or '¹' or '²' or '³')
            throw new ArgumentException(L.T("names.reserved",name));
        if(RecordingRecovery.SourceSuffix(name) is not null)
            throw new ArgumentException(L.T("names.recoveryReserved",name));
    }
    internal static void Validate(string prefix,string format,int digits)
    {
        if(!ValidPrefix(prefix)||!DateFormats.Contains(format)||digits is <3 or >6)throw new ArgumentException(L.T("names.invalid"));
    }
    internal static string Base(string prefix,string format,int digits,DateTime time,int number)
    {
        Validate(prefix,format,digits);
        return prefix+(format=="None"?"":time.ToString(format,CultureInfo.InvariantCulture)+"_")+number.ToString("D"+digits,CultureInfo.InvariantCulture);
    }
    internal static OutputName ReserveSibling(string folder,string stemName,string extension)
    {
        if(string.IsNullOrWhiteSpace(stemName)||stemName.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new ArgumentException(nameof(stemName));
        ValidateFinalName(stemName+extension);
        folder=Path.GetFullPath(folder);Directory.CreateDirectory(folder);
        for(int i=0;i<int.MaxValue;i++)
        {
            string stem=Path.Combine(folder,stemName+(i==0?"":"_"+i.ToString("D3",CultureInfo.InvariantCulture))),lockPath=stem+".rrlock";
            var lease=ReserveLock(lockPath);if(lease is null)continue;
            try{if(Directory.EnumerateFileSystemEntries(folder,Path.GetFileName(stem)+".*").Any(p=>!string.Equals(p,lockPath,StringComparison.OrdinalIgnoreCase))){lease.Dispose();continue;}return new OutputName(stem,extension,lease);}catch{lease.Dispose();throw;}
        }
        throw new IOException(L.T("names.exhausted"));
    }
    internal static string Candidate(string prefix,string format,int digits,DateTime time,long number,bool onlyOnCollision,string separator=DefaultSeparator,bool sequential=false,string suffix="")
    {
        Validate(prefix,format,digits);
        if(!ValidPrefix(separator)||!ValidPrefix(suffix))throw new ArgumentException(L.T("names.invalid"));
        string stem=prefix+(format=="None"?"":time.ToString(format,CultureInfo.InvariantCulture));
        if(suffix.StartsWith('_'))stem=stem.TrimEnd('_');
        stem+=suffix;
        if(onlyOnCollision&&number==0&&stem.Length>0)return stem;
        if(sequential&&!onlyOnCollision)number%=NumberCapacity(digits);
        else number=Math.Max(1,number);
        return stem+(stem.Length==0||separator==DefaultSeparator&&stem.EndsWith('_')?"":separator)+number.ToString("D"+digits,CultureInfo.InvariantCulture);
    }
    internal static string WithSuffix(string stem,string prefix,string format,string suffix,string separator=DefaultSeparator)
    {
        if(!ValidPrefix(suffix))throw new ArgumentException(L.T("names.invalid"));
        if(suffix.Length==0)return stem;
        int length=prefix.Length+(format=="None"?0:format.Length);
        if(stem.Length<length)throw new ArgumentException(nameof(stem));
        string head=stem[..length],tail=stem[length..];
        if(suffix.StartsWith('_'))head=head.TrimEnd('_');
        if(tail.Length==0)return head+suffix;
        if(separator.Length>0&&tail.StartsWith(separator,StringComparison.Ordinal))tail=tail[separator.Length..];
        return head+suffix+separator+tail;
    }
    internal static OutputName Reserve(string folder,string prefix,string format,int digits,string extension,DateTime? time=null,bool onlyOnCollision=false,string suffix="",string separator=DefaultSeparator,FileNumberSequence? sequence=null)
    {
        Validate(prefix,format,digits);if(!ValidPrefix(suffix)||!ValidPrefix(separator))throw new ArgumentException(L.T("names.invalid"));folder=System.IO.Path.GetFullPath(folder);Directory.CreateDirectory(folder);
        if(onlyOnCollision)sequence=null;
        var timestamp=time??DateTime.Now;
        string FileStem(long number)=>Candidate(prefix,format,digits,timestamp,number,onlyOnCollision,separator,sequence is not null,suffix);
        OutputName? TryReserve(string fileStem)
        {
            ValidateFinalName(fileStem+extension);
            string stem=System.IO.Path.Combine(folder,fileStem);
            if(File.Exists(stem+extension))return null;
            string lockPath=stem+".rrlock";
            var lease=ReserveLock(lockPath);if(lease is null)return null;
            try
            {
                bool exists=HasReservedOutput(stem,extension)||RecordingIntermediates.Any(suffix=>HasReservedOutput(stem,suffix));
                if(exists){lease.Dispose();return null;}
                return new OutputName(stem,extension,lease){ReserveReplacement=ReserveNext};
            }
            catch{lease.Dispose();throw;}
        }
        OutputName ReserveNext()
        {
            HashSet<int>? existing=null;
            OutputName? TryNumber(int number,int attempt)
            {
                if(attempt==256&&format is ("None" or "yyMMdd" or "yy-MM-dd" or "yyyyMMdd" or "yyyy-MM-dd"))
                {
                    try
                    {
                        existing=ReadExistingNumbers(folder,FileStem(1)[..^digits],extension,digits);
                    }
                    catch(Exception error)when(error is IOException or UnauthorizedAccessException){}
                }
                return existing?.Contains(number)==true?null:TryReserve(FileStem(number));
            }
            if(sequence is not null)return sequence.Reserve(digits,TryNumber);
            int first=onlyOnCollision?0:1;
            for(int number=first;number<int.MaxValue;number++)
                if(TryNumber(number,number-first) is {} name)return name;
            throw new IOException(L.T("names.exhausted"));
        }
        return ReserveNext();
    }
    static HashSet<int> ReadExistingNumbers(string folder,string head,string extension,int digits)
    {
        var numbers=new HashSet<int>();
        var entries=new FileSystemEnumerable<int>(folder,(ref FileSystemEntry entry)=>
        {
            if(entry.IsDirectory)return -1;
            var name=entry.FileName;
            int length=name.Length-head.Length-extension.Length;
            if(length<digits||!name.StartsWith(head,StringComparison.Ordinal)||!name.EndsWith(extension,StringComparison.Ordinal))return -1;
            var number=name.Slice(head.Length,length);
            if(length>digits&&number[0]=='0')return -1;
            return int.TryParse(number,NumberStyles.None,CultureInfo.InvariantCulture,out int value)?value:-1;
        },new EnumerationOptions{IgnoreInaccessible=false,AttributesToSkip=0});
        foreach(int number in entries)if(number>=0)numbers.Add(number);
        return numbers;
    }
    static bool HasReservedOutput(string stem,string extension)
    {
        string path=stem+extension;
        return File.Exists(path)||Directory.Exists(path)||File.Exists(path+".partial")||Directory.Exists(path+".partial");
    }
}

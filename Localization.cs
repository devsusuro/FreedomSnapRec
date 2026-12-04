using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace FreedomSnapRec;

internal static class L
{
    static readonly Dictionary<string,string> builtIn=ReadEmbedded();
    static Dictionary<string,string> korean=new(builtIn), current=new(builtIn);
    internal static string Language {get;private set;}="ko-KR";
    internal static string DirectoryPath=>Path.Combine(AppContext.BaseDirectory,"Languages",Language);
    internal static string? Load(string code)
    {
        Language=code=="en-US"?code:"ko-KR";
        korean=new(builtIn);current=new(builtIn);
        var errors=new List<string>();
        ReadFile("ko-KR",korean,errors);current=new(korean);
        if(Language!="ko-KR")ReadFile(Language,current,errors);
        return errors.Count==0?null:string.Join("\r\n",errors);
    }
    static Dictionary<string,string> ReadEmbedded()
    {
        using var stream=typeof(L).Assembly.GetManifestResourceStream("FreedomSnapRec.DefaultLanguage")!;
        return Parse(stream,"ko-KR");
    }
    static Dictionary<string,string> Parse(Stream stream,string code)
    {
        using var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=2_000_000});
        var root=XDocument.Load(reader).Root??throw new FormatException("Missing language root.");
        if(root.Name!="language"||(string?)root.Attribute("code")!=code)throw new FormatException("Language code does not match the folder.");
        return root.Elements("text").ToDictionary(e=>(string?)e.Attribute("id")??throw new FormatException("Missing text id."),e=>e.Value);
    }
    static void ReadFile(string code,Dictionary<string,string> target,List<string> errors)
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Languages",code,"ui.xml");
        try {using var stream=File.OpenRead(path);var values=Parse(stream,code);foreach(var pair in values)target[pair.Key]=pair.Value;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or XmlException or ArgumentException or FormatException){errors.Add(path+"\r\n"+e.Message);}
    }
    internal static string T(string id,params object[] args)
    {
        string value=current.GetValueOrDefault(id,korean.GetValueOrDefault(id,id));
        if(args.Length==0)return value;
        try{return string.Format(CultureInfo.InvariantCulture,value,args);}
        catch(FormatException){try{return string.Format(CultureInfo.InvariantCulture,korean.GetValueOrDefault(id,id),args);}catch(FormatException){return id;}}
    }
    internal static string? KeyFor(string value)=>current.FirstOrDefault(p=>p.Value==value).Key??korean.FirstOrDefault(p=>p.Value==value).Key;
    internal static string ReferenceText(string code,string id,string fallback)
    {
        var values=new Dictionary<string,string>();ReadFile(code,values,new List<string>());return values.GetValueOrDefault(id,fallback);
    }
    internal static string Av1Text(bool hasAmd)=>hasAmd?T("codec.av1"):"AV1";
    internal static string ChoiceText(string value)=>value switch{"AV1"=>Av1Text(GpuInventory.HasAmd),"WindowsGraphicsCapture"=>T("capture.wgcLabel"),D3D12GameSource.CaptureApi=>T("capture.game.method"),"FFV1"=>T("codec.ffv1"),"UtVideo"=>T("codec.utvideo"),"Range"=>T("qp.range"),"Fixed"=>T("qp.fixed"),"MPEG4"=>T("codec.mpeg4"),"HEVC"=>T("codec.hevc"),"Seconds"=>T("keyframe.seconds"),"Frames"=>T("keyframe.frames"),"화면+소리"=>T("mode.both"),"화면만"=>T("mode.video"),"소리만"=>T("mode.audio"),"모노"=>T("channels.mono"),"스테레오"=>T("channels.stereo"),"Quad"=>T("channels.quad"),"KeepInputChannels"=>T("channels.keepInput"),_=>value};
}

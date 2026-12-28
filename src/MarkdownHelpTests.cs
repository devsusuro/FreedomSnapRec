using System.Text.Json;
namespace FreedomSnapRec;
internal static class MarkdownHelpTests
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}}
        Check("Bold headings, inline emphasis, Unicode, links and plain tooltip",()=>
        {
            const string content="# 제목 日本語\n\nNormal **강조** normal `code`\n[Microsoft](https://learn.microsoft.com/)";
            using var text=HelpService.CreateHelpText(content);
            if(text.Text.Contains("**")||text.Text.Contains("[Microsoft]")||!text.Text.Contains("Microsoft (https://learn.microsoft.com/)"))throw new Exception("Visible syntax or lost URL");
            text.Select(0,2);if(text.SelectionFont?.Bold!=true)throw new Exception("Heading not bold");
            text.Select(text.Text.IndexOf("강조"),2);if(text.SelectionFont?.Bold!=true)throw new Exception("Emphasis not bold");
            text.Select(text.Text.IndexOf("Normal"),6);if(text.SelectionFont?.Bold!=false)throw new Exception("Bold leaked");
            if(!HelpMarkdown.PlainText(content).StartsWith("제목 日本語\r\n\r\nNormal 강조 normal code"))throw new Exception("Tooltip text");
        });
        Check("MD preferred, live edits, legacy TXT fallback",()=>
        {
            var folder=Path.Combine(directory,"help");Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"test.txt"),"legacy");using var help=new HelpService(folder);
            if(help.Read("test","")!="legacy")throw new Exception("Legacy fallback");
            File.WriteAllText(Path.Combine(folder,"test.md"),"**new**\ntext");
            if(!help.Read("test","").StartsWith("**new**\r\n"))throw new Exception("MD priority");
            File.WriteAllText(Path.Combine(folder,"test.md"),"edited");if(help.Read("test","")!="edited")throw new Exception("Cached help");
        });
        foreach(var lang in new[]{"ko-KR","en-US"})Check(lang+" help filename footer",()=>
        {
            L.Load(lang);using var service=new HelpService();
            string footer="\n\n\n* "+(lang=="ko-KR"?"파일명":"Filename")+" : ";
            foreach(var file in Directory.GetFiles(L.DirectoryPath).Where(p=>Path.GetExtension(p) is ".md" or ".txt"))
            {
                string name=Path.GetFileName(file);
                string content=name=="about.txt"?HelpService.ReadProgramInfo(file,true):service.ReadForDialog(Path.GetFileNameWithoutExtension(file),"");
                string expected=File.ReadAllText(file).TrimEnd('\r','\n').ReplaceLineEndings("\n")+footer+name;
                if(content.ReplaceLineEndings("\n")!=expected)throw new Exception(name);
                using var box=HelpService.CreateHelpText(content);
                if(!box.Text.ReplaceLineEndings("\n").EndsWith(footer+name))throw new Exception("Render "+name);
            }
            string folder=Path.Combine(directory,lang);Directory.CreateDirectory(folder);
            using var custom=new HelpService(folder);
            File.WriteAllText(Path.Combine(folder,"example.txt"),"Body\n\nFile: example.txt\n");
            if(custom.ReadForDialog("example","").ReplaceLineEndings("\n")!="Body"+footer+"example.txt")throw new Exception("Legacy footer");
            if(custom.ReadForDialog("missing","").ReplaceLineEndings("\n").Contains(footer))throw new Exception("Missing file");
        });
        foreach(var code in new[]{"ko-KR","en-US"})Check(code+": all help renders / preview",()=>
        {
            L.Load(code);using var help=new HelpService();
            var folder=L.DirectoryPath;var files=Directory.GetFiles(folder,"*.md");
            if(files.Length<92||!File.Exists(Path.Combine(folder,"about.txt")))throw new Exception("Incomplete migration");
            foreach(var path in files){using var box=HelpService.CreateHelpText(File.ReadAllText(path));if(box.Text.Contains("**"))throw new Exception("Raw bold markers: "+path);box.Select(0,1);if(System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path),@"^(#{1,6} |\*\*)")&&box.SelectionFont?.Bold!=true)throw new Exception("Missing title: "+path);}
            string doc=help.Read("hardware_encoding","");
            using var form=new Form{Size=new Size(720,620),Text=code};var text=HelpService.CreateHelpText(doc);form.Controls.Add(text);form.Show();Application.DoEvents();
            using var bmp=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bmp,new Rectangle(Point.Empty,form.Size));bmp.Save(Path.Combine(directory,code+"-help.png"));form.Close();
        });
        Check("Saving border exact RGB and normal restoration",()=>
        {
            using var area=new AreaForm(new Rectangle(20,20,600,448));area.Saving=true;
            if(area.BorderColor.ToArgb()!=Color.FromArgb(255,128,64).ToArgb())throw new Exception("Saving RGB");
            area.Saving=false;if(area.BorderColor!=Color.DeepSkyBlue)throw new Exception("Idle color");
        });
        File.WriteAllText(Path.Combine(directory,"markdown-help-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}

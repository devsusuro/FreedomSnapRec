namespace FreedomSnapRec;
// Bounded process memory only. No persistence or file I/O.
internal sealed class MemoryMessageLog
{
    internal const int MaximumLines=300;
    readonly Queue<string> lines=new();
    int characters;
    internal event Action? Changed;
    internal string? LastMessage{get;private set;}
    internal string Text=>string.Join("\r\n",lines);
    internal int Count=>lines.Count;
    internal void Append(string title,string message)
    {
        if(message==LastMessage)return;
        if(lines.Count>0){Push("");Push("");}
        if(!string.IsNullOrWhiteSpace(title)&&title!=L.T("ui.105")&&title!=L.T("ui.063"))Push(title);
        foreach(string line in message.ReplaceLineEndings("\n").Split('\n'))Push(line);
        LastMessage=message.Length<=16384?message:message[^16384..];Changed?.Invoke();
    }
    void Push(string line)
    {
        string stored=line.Length>8192?line[..8192]:line;lines.Enqueue(stored);characters+=stored.Length+2;
        while(lines.Count>MaximumLines||characters>128*1024)characters-=lines.Dequeue().Length+2;
    }
}

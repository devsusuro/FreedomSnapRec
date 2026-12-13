using System.IO.MemoryMappedFiles;
namespace FreedomSnapRec;
internal static class GamePublicationTrace
{
    internal record Entry(long Serial,ulong Ticks,ulong Window,ulong Source,uint Api,uint Operation,ulong Flags,uint Format,uint Rgb,uint Pink,uint Samples,uint Width,uint Height,ulong Frame);
    internal static Entry[] Read(int pid,long after=0)
    {
        try
        {
            using var map=MemoryMappedFile.OpenExisting($"Local\\SnapRec.PublicationTrace.{pid}",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            if(view.Capacity<10272||view.ReadUInt64(0)!=0x3152545353||view.ReadUInt64(8)!=80||view.ReadUInt64(16)!=128)return [];
            long last=view.ReadInt64(24);var rows=new List<Entry>();
            for(long serial=Math.Max(Math.Max(1,last-127),after+1);serial<=last;serial++)
            {
                long p=32+(serial-1)%128*80;if(view.ReadInt64(p)!=serial)continue;
                var row=new Entry(serial,view.ReadUInt64(p+8),view.ReadUInt64(p+16),view.ReadUInt64(p+24),view.ReadUInt32(p+32),view.ReadUInt32(p+36),view.ReadUInt64(p+40),view.ReadUInt32(p+48),view.ReadUInt32(p+52),view.ReadUInt32(p+56),view.ReadUInt32(p+60),view.ReadUInt32(p+64),view.ReadUInt32(p+68),view.ReadUInt64(p+72));
                Thread.MemoryBarrier();if(view.ReadInt64(p)==serial)rows.Add(row);
            }
            return rows.ToArray();
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return [];}
    }
}

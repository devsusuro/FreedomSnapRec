using System.Buffers.Binary;
using System.Numerics;
using NAudio.Wave;

namespace FreedomSnapRec;

internal readonly record struct AudioChannelLayout(uint Mask)
{
    const uint Mono=0x4, Stereo=0x3, Quad=0x33, Surround51=0x3f, Surround71=0x63f;
    internal static readonly string[] Choices=["스테레오","모노","Quad","5.1","7.1","KeepInputChannels"];
    static readonly int[] Counts=[2,1,4,6,8,0];
    static readonly string[] WaveSpeakers=["FL","FR","FC","LFE","BL","BR","FLC","FRC","BC","SL","SR","TC",
        "TFL","TFC","TFR","TBL","TBC","TBR"];
    internal int Channels=>BitOperations.PopCount(Mask);
    internal string Argument=>$"0x{Mask:x}";
    internal static string Choice(int count)=>Choices[Math.Max(0,Array.IndexOf(Counts,count))];
    internal static int Count(string choice)=>Counts[Math.Max(0,Array.IndexOf(Choices,choice))];
    internal static bool IsChoice(int count)=>Counts.Contains(count);
    internal static bool CanSelect(string codec,int count,string container,bool audioOnly)
        =>IsChoice(count)&&(count<=2||codec!="MP3"&&(audioOnly||codec!="PCM"||container!="mkv"));
    internal static AudioChannelLayout Explicit(int count)=>new(count switch
    {
        1=>Mono,2=>Stereo,4=>Quad,6=>Surround51,8=>Surround71,
        _=>throw new ArgumentOutOfRangeException(nameof(count))
    });

    internal static AudioChannelLayout? FromDevice(WaveFormat format)
    {
        if(format is WaveFormatExtensible extensible)
        {
            // NAudio serializes the mask after the four-byte chunk length.
            using var bytes=new MemoryStream(44);
            using var writer=new BinaryWriter(bytes);
            extensible.Serialize(writer);
            uint mask=BinaryPrimitives.ReadUInt32LittleEndian(bytes.GetBuffer().AsSpan(24,4));
            if(BitOperations.PopCount(mask)==format.Channels)return new(mask);
        }
        return format.Channels is 1 or 2?Explicit(format.Channels):null;
    }

    internal static AudioChannelLayout? FromWaveFormatChunk(ReadOnlySpan<byte> format)
    {
        if(format.Length<40||BinaryPrimitives.ReadUInt16LittleEndian(format)!=0xfffe||
            BinaryPrimitives.ReadUInt16LittleEndian(format[16..])<22)return null;
        uint mask=BinaryPrimitives.ReadUInt32LittleEndian(format[20..]);
        int channels=BinaryPrimitives.ReadUInt16LittleEndian(format[2..]);
        return mask!=0&&(mask&~0x3ffffu)==0&&BitOperations.PopCount(mask)==channels?new(mask):null;
    }

    internal static AudioChannelLayout? FromProbe(string? description,int channels)
    {
        uint mask=description switch
        {
            "mono"=>Mono,"stereo"=>Stereo,"2.1"=>0xb,"3.0"=>0x7,"3.0(back)"=>0x103,"4.0"=>0x107,
            "quad"=>Quad,"quad(side)"=>0x603,"3.1"=>0xf,"5.0"=>0x37,"5.0(side)"=>0x607,"4.1"=>0x10f,
            "5.1"=>Surround51,"5.1(side)"=>0x60f,"6.0"=>0x707,"6.0(front)"=>0x6c3,"3.1.2"=>0x500f,
            "hexagonal"=>0x137,"6.1"=>0x70f,"6.1(back)"=>0x13f,"6.1(front)"=>0x6cb,
            "7.0"=>0x637,"7.0(front)"=>0x6c7,"7.1"=>Surround71,"7.1(wide)"=>0xff,"7.1(wide-side)"=>0x6cf,
            "5.1.2"=>0x560f,"5.1.2(back)"=>0x503f,"5.1.4"=>0x2d60f,"7.1.2"=>0x563f,"7.1.4"=>0x2d63f,"9.1.4"=>0x2d6ff,
            "octagonal"=>0x737,"cube"=>0x2d033,
            _=>0u
        };
        if(mask==0&&description is not null&&description.IndexOf(" channels (",StringComparison.Ordinal) is int start&&start>=0&&description.EndsWith(')'))
        {
            foreach(string speaker in description[(start+11)..^1].Split('+'))
            {
                int bit=Array.IndexOf(WaveSpeakers,speaker);
                if(bit<0)return null;
                mask|=1u<<bit;
            }
        }
        return mask!=0&&BitOperations.PopCount(mask)==channels?new(mask):null;
    }

    internal static bool Supports(string codec,AudioChannelLayout layout)
    {
        // Layouts that round-trip through the bundled encoders with the same
        // speaker positions. AAC, for example, reports 5.1(side) as 5.1(back).
        return codec switch
        {
            "MP3"=>layout.Mask is Mono or Stereo,
            "Opus"=>layout.Mask is Mono or Stereo or 0x7 or Quad or 0x37 or Surround51 or 0x70f or Surround71,
            "AAC"=>layout.Mask is Mono or Stereo or 0xb or 0x7 or 0x103 or 0x107 or Quad or 0xf
                or 0x37 or 0x10f or Surround51 or 0x137 or 0x13f or 0x637 or Surround71 or 0xff or 0x737,
            "PCM" or "FLAC"=>layout.Channels is >=1 and <=8&&(layout.Mask&~0x3ffffu)==0,
            _=>false
        };
    }

    internal string RoutingFilter(AudioChannelLayout? source,bool allowLayoutGuess)
    {
        const uint heights=0x3f800;
        if(source is {} elevated&&(elevated.Mask&~Mask&heights)!=0)
            return FoldHeightChannels(elevated.Mask,elevated.Mask&~Mask&heights);
        if(!NeedsRouting)
            return source?.Mask==Mask?$"aformat=channel_layouts={Argument}":DownmixFilter;
        if(source is null&&allowLayoutGuess||source is {} input&&input.Channels>2&&DropsSpeaker(input.Mask))
            return DownmixFilter;
        return Pan(source);
    }

    // Keep the same mix coefficients for both float and integer encoder inputs.
    string DownmixFilter=>$"aresample=out_chlayout={Argument}:rematrix_maxval=1";

    string FoldHeightChannels(uint input,uint heights)
    {
        const uint fl=1,fr=2,fc=4,bl=0x10,br=0x20,bc=0x100,sl=0x200,sr=0x400;
        uint output=Mask;
        uint intermediate=input&~heights;
        var additions=new Dictionary<uint,List<string>>();
        uint First(uint choices)
        {
            uint available=output&choices;
            return available==0?0:1u<<BitOperations.TrailingZeroCount(available);
        }
        uint Rear(uint back,uint side,uint front)
        {
            if((output&back)!=0)return (input&back)==0&&(input&side)!=0?side:back;
            if((output&side)!=0)return (input&side)==0&&(input&back)!=0?back:side;
            return (output&bc)!=0?bc:First(front|fc);
        }
        uint rearLeft=Rear(bl,sl,fl),rearRight=Rear(br,sr,fr);
        uint frontLeft=First(fl|fc),frontRight=First(fr|fc);
        for(int bit=11;bit<18;bit++)
        {
            uint speaker=1u<<bit;
            if((heights&speaker)==0)continue;
            var (left,right)=bit switch
            {
                11 or 13=>(First(fc)!=0?fc:frontLeft,First(fc)!=0?fc:frontRight),
                12=>(frontLeft,0u),14=>(frontRight,0u),
                15=>(rearLeft,0u),17=>(rearRight,0u),
                _=>(rearLeft,rearRight)
            };
            if(left==0&&right==0)left=First(Mask);
            string signal=$"0.70710678*c{BitOperations.PopCount(input&(speaker-1))}";
            Add(left);
            if(right!=left)Add(right);

            void Add(uint speakerPosition)
            {
                if(speakerPosition==0)return;
                intermediate|=speakerPosition;
                if(!additions.TryGetValue(speakerPosition,out var contributions))
                    additions[speakerPosition]=contributions=new();
                contributions.Add(signal);
            }
        }

        var channels=new List<string>();
        for(int bit=0;bit<18;bit++)
        {
            uint speaker=1u<<bit;
            if((intermediate&speaker)==0)continue;
            string label=$"c{channels.Count}";
            string original=(input&speaker)==0?"":$"c{BitOperations.PopCount(input&(speaker-1))}";
            if(!additions.TryGetValue(speaker,out var contributions)){channels.Add($"{label}={original}");continue;}
            // Normalize only when several full-scale inputs could clip this channel.
            string mixed=string.Join('+',contributions);
            if(original.Length>0)channels.Add($"{label}<{original}+{mixed}");
            else channels.Add(contributions.Count>1?$"{label}<{mixed}":$"{label}={mixed}");
        }
        string filter=$"pan=0x{intermediate:x}|{string.Join('|',channels)}";
        return intermediate==Mask?filter:$"{filter},{DownmixFilter}";
    }

    bool DropsSpeaker(uint input)
    {
        // A lone side speaker can be mapped directly to the same-side back
        // position, and vice versa. Fold both signals if both are present.
        uint unassigned=input&~Mask&~0x8u;
        foreach(var (side,back) in new (uint Side,uint Back)[]{(0x200,0x10),(0x400,0x20)})
        {
            if((Mask&back)!=0&&(input&back)==0)unassigned&=~side;
            if((Mask&side)!=0&&(input&side)==0)unassigned&=~back;
        }
        return unassigned!=0;
    }

    string Pan(AudioChannelLayout? source)
    {
        var channels=new List<string>(Channels);
        uint available=source?.Mask??0;
        bool centerToFront=available==Mono&&(Mask&Stereo)==Stereo;
        for(int bit=0;bit<18;bit++)
        {
            uint speaker=1u<<bit;
            if((Mask&speaker)==0)continue;
            uint input=speaker;
            if(centerToFront)
                channels.Add($"c{channels.Count}="+(speaker is 1 or 2?"0.70710678*c0":"0*c0"));
            else
            {
                // Preserve left/right surround signals when a device uses the
                // side pair and the requested format uses the back pair, or vice versa.
                uint alternate=speaker switch{0x10=>0x200,0x20=>0x400,0x200=>0x10,0x400=>0x20,_=>0};
                if((available&input)==0&&(Mask&alternate)==0)input=alternate;
                string value=(available&input)==0?"0*c0":$"c{BitOperations.PopCount(available&(input-1))}";
                channels.Add($"c{channels.Count}={value}");
            }
        }
        return $"pan={Argument}|{string.Join('|',channels)}";
    }

    internal bool NeedsRouting=>Mask is not (Mono or Stereo);
}

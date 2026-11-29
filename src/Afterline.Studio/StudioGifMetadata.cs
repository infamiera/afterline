// Copyright (c) 2026 infamiera. All rights reserved. See LICENSE.
using System.Text;

namespace Afterline.Studio;

// WIC supplies the image/palette/LZW blocks. Write timing and loop blocks
// explicitly because the WPF encoder can ignore per-frame BitmapMetadata.
internal static class StudioGifMetadata
{
    internal static (IReadOnlyList<TimeSpan> Delays,int Loops) Read(Stream input)
    {
        using var reader=new BinaryReader(input,Encoding.ASCII,true);
        byte[] Bytes(int n){var b=reader.ReadBytes(n);if(b.Length!=n)throw new InvalidDataException("Truncated GIF.");return b;}
        void Skip(int n){_ = Bytes(n);}
        void Blocks(){while(true){int n=reader.ReadByte();if(n==0)return;Skip(n);}}
        byte[] header=Bytes(13);
        if(Encoding.ASCII.GetString(header,0,6) is not ("GIF87a" or "GIF89a"))throw new InvalidDataException("Invalid GIF signature.");
        if((header[10]&128)!=0)Skip(3*(1<<((header[10]&7)+1)));
        var delays=new List<TimeSpan>();int delay=10,loops=0;
        while(true)
        {
            byte marker=reader.ReadByte();
            if(marker==0x3B)return(delays,loops);
            if(marker==0x21)
            {
                byte label=reader.ReadByte();
                if(label==0xF9)
                {if(reader.ReadByte()!=4)throw new InvalidDataException("Invalid GIF control.");var gce=Bytes(4);delay=gce[1]|gce[2]<<8;if(reader.ReadByte()!=0)throw new InvalidDataException("Invalid GIF control terminator.");}
                else if(label==0xFF)
                {
                    string name=Encoding.ASCII.GetString(Bytes(reader.ReadByte()));
                    bool loop=name is "NETSCAPE2.0" or "ANIMEXTS1.0";
                    while(true){int n=reader.ReadByte();if(n==0)break;byte[] b=Bytes(n);if(loop&&b.Length>=3&&b[0]==1)loops=b[1]|b[2]<<8;}
                }
                else Blocks();
            }
            else if(marker==0x2C)
            {
                byte[] descriptor=Bytes(9);if((descriptor[8]&128)!=0)Skip(3*(1<<((descriptor[8]&7)+1)));
                reader.ReadByte();Blocks();delays.Add(TimeSpan.FromMilliseconds(delay>0?delay*10:100));delay=10;
            }
            else throw new InvalidDataException("Invalid GIF block marker.");
        }
    }
    internal static void Rewrite(Stream input, Stream output, IReadOnlyList<TimeSpan> delays, int loops)
    {
        using var reader = new BinaryReader(input, Encoding.ASCII, true);
        using var writer = new BinaryWriter(output, Encoding.ASCII, true);
        byte[] Read(int count)
        {
            byte[] value=reader.ReadBytes(count);
            if(value.Length!=count)throw new InvalidDataException("Truncated GIF block.");
            return value;
        }
        void Blocks(bool copy)
        {
            while(true){byte count=reader.ReadByte();if(copy)writer.Write(count);if(count==0)return;byte[] block=Read(count);if(copy)writer.Write(block);}
        }
        byte[] header=Read(13);
        if(Encoding.ASCII.GetString(header,0,6) is not ("GIF87a" or "GIF89a"))throw new InvalidDataException("Invalid GIF signature.");
        Encoding.ASCII.GetBytes("GIF89a").CopyTo(header,0);writer.Write(header);
        if((header[10]&0x80)!=0)writer.Write(Read(3*(1<<((header[10]&7)+1))));
        int repeat=Math.Clamp(loops,0,ushort.MaxValue);
        writer.Write(new byte[]{0x21,0xFF,11});writer.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        writer.Write(new byte[]{3,1,(byte)repeat,(byte)(repeat>>8),0});
        byte[]? control=null;int frame=0;
        void Control()
        {
            if(frame>=delays.Count)throw new InvalidDataException("Unexpected GIF frame count.");
            int ticks=Math.Clamp((int)Math.Round(delays[frame].TotalMilliseconds/10),1,ushort.MaxValue);
            byte packed=(byte)(((control?[0]??0)&3)|(2<<2));
            writer.Write(new byte[]{0x21,0xF9,4,packed,(byte)ticks,(byte)(ticks>>8),control?[3]??0,0});
            control=null;
        }
        while(true)
        {
            byte marker=reader.ReadByte();
            if(marker==0x3B)
            {
                if(frame!=delays.Count)throw new InvalidDataException("GIF frame count does not match timing.");
                writer.Write(marker);return;
            }
            if(marker==0x21)
            {
                byte label=reader.ReadByte();
                if(label==0xF9)
                {if(reader.ReadByte()!=4)throw new InvalidDataException("Invalid GIF control.");control=Read(4);if(reader.ReadByte()!=0)throw new InvalidDataException("Invalid GIF control terminator.");}
                else if(label==0xFF)
                {
                    byte count=reader.ReadByte();byte[] application=Read(count);
                    bool loop=Encoding.ASCII.GetString(application) is "NETSCAPE2.0" or "ANIMEXTS1.0";
                    if(!loop){writer.Write(marker);writer.Write(label);writer.Write(count);writer.Write(application);}Blocks(!loop);
                }
                else {writer.Write(marker);writer.Write(label);Blocks(true);}
            }
            else if(marker==0x2C)
            {
                Control();writer.Write(marker);byte[] descriptor=Read(9);writer.Write(descriptor);
                if((descriptor[8]&0x80)!=0)writer.Write(Read(3*(1<<((descriptor[8]&7)+1))));
                writer.Write(reader.ReadByte());Blocks(true);frame++;
            }
            else throw new InvalidDataException("Invalid GIF block marker.");
        }
    }
    internal static void PrepareFile(string encoded, string prepared, IReadOnlyList<TimeSpan> delays, int loops)
    {
        using var input=File.OpenRead(encoded);
        using var output=new FileStream(prepared,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        Rewrite(input,output,delays,loops);output.Flush(true);
    }
}

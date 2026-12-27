#if UNITY_EDITOR
using System;
using System.IO;

// Independent LZ4 blocks. Offsets refer only to the current block.
internal sealed class PavXLz4
{
    readonly int[] positions = new int[65536];

    static int Key(byte[] a, int i)
    {
        uint word = (uint)(a[i] | a[i+1]<<8 | a[i+2]<<16 | a[i+3]<<24);
        return (int)(unchecked(word * 2654435761u) >> 16);
    }

    static void Extra(byte[] output, ref int end, int length)
    {
        if (length < 15) return;
        length -= 15;
        while (length >= 255) { output[end++] = 255; length -= 255; }
        output[end++] = (byte)length;
    }

    // Zero means store the original bytes. Stop early on incompressible blocks.
    public int Encode(byte[] src, int size, byte[] output)
    {
        if (size < 64) return 0;
        Array.Clear(positions, 0, positions.Length);
        int start = 0, i = 0, end = 0;
        while (i <= size - 12)
        {
            int key = Key(src, i);
            int match = positions[key] - 1;
            positions[key] = i + 1;
            if (match < 0 || i - match > 65535 ||
                src[i] != src[match] || src[i+1] != src[match+1] ||
                src[i+2] != src[match+2] || src[i+3] != src[match+3])
            {
                i += 1 + ((i - start) >> 9);
                continue;
            }

            int n = 4;
            while (i+n < size-5 && src[i+n] == src[match+n]) n++;
            int literals = i-start;
            if (end + literals + (literals+n)/255 + 6 >= size) return 0;
            output[end++] = (byte)((Math.Min(15,literals)<<4) | Math.Min(15,n-4));
            Extra(output, ref end, literals);
            Buffer.BlockCopy(src,start,output,end,literals);
            end += literals;
            output[end++] = (byte)(i-match);
            output[end++] = (byte)((i-match)>>8);
            Extra(output, ref end, n-4);
            i += n;
            start = i;
        }
        int tail = size-start;
        if (end + tail + tail/255 + 2 >= size) return 0;
        output[end++] = (byte)(Math.Min(15,tail)<<4);
        Extra(output, ref end, tail);
        Buffer.BlockCopy(src,start,output,end,tail);
        return end+tail;
    }

    static int Length(byte[] src, ref int i, int size, int value)
    {
        if (value != 15) return value;
        byte b;
        do
        {
            if (i>=size) throw new InvalidDataException("Truncated LZ4 length");
            b=src[i++];
            value=checked(value+b);
        } while (b==255);
        return value;
    }

    public static void Decode(byte[] src, int size, byte[] output, int expected)
    {
        if(size<1 || size>src.Length || expected<0 || expected>output.Length)
            throw new InvalidDataException("Invalid LZ4 size");
        int i=0, end=0;
        while (i<size)
        {
            byte token=src[i++];
            int n=Length(src,ref i,size,token>>4);
            if(n>size-i || n>expected-end) throw new InvalidDataException("Invalid LZ4 literals");
            Buffer.BlockCopy(src,i,output,end,n);
            end+=n; i+=n;
            if(i==size && end==expected)return;
            if(size-i<2)throw new InvalidDataException("Truncated LZ4 offset");
            int offset=src[i] | src[i+1]<<8;
            i+=2;
            n=checked(4+Length(src,ref i,size,token&15));
            if(offset==0 || offset>end || n>expected-end)throw new InvalidDataException("Invalid LZ4 match");
            // Doubling works even when the match overlaps its source.
            int from=end-offset;
            while(n>0)
            {
                int copy=Math.Min(n,end-from);
                Buffer.BlockCopy(output,from,output,end,copy);
                n-=copy; end+=copy;
            }
        }
        throw new InvalidDataException("Missing LZ4 tail");
    }
}
#endif

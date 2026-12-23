namespace Shoyee.Voice.DeepSeek;

/// <summary>WAV 头里转写需要的字段。</summary>
/// <param name="FormatTag">格式标签，1 = PCM。</param>
/// <param name="ChannelCount">声道数。</param>
/// <param name="SampleRate">采样率（Hz）。</param>
/// <param name="BitsPerSample">位深。</param>
internal readonly record struct WavFormat(ushort FormatTag, ushort ChannelCount, int SampleRate, ushort BitsPerSample);

/// <summary>
/// 只读 WAV 的 <c>fmt </c> 块，不做解码。DeepSeek 转写只收 16-bit PCM，
/// 上传前先给出可操作的错误，别等接口返回 400。
/// </summary>
internal static class WavHeader
{
    /// <summary>读取 WAV 格式；不是合法 RIFF/WAVE 或缺 <c>fmt </c> 块返回 false。</summary>
    /// <param name="path">WAV 文件路径。</param>
    /// <param name="format">解析出的格式。</param>
    public static bool TryRead(string path, out WavFormat format)
    {
        format = default;
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            stream.ReadExactly(header);
            if (header[0] != 'R' || header[1] != 'I' || header[2] != 'F' || header[3] != 'F'
                || header[8] != 'W' || header[9] != 'A' || header[10] != 'V' || header[11] != 'E')
            {
                return false;
            }

            Span<byte> chunk = stackalloc byte[8];
            while (true)
            {
                stream.ReadExactly(chunk);
                var id = System.Text.Encoding.ASCII.GetString(chunk[..4]);
                var size = BitConverter.ToInt32(chunk[4..]);
                if (size < 0)
                {
                    return false;
                }

                if (id == "fmt ")
                {
                    if (size < 16)
                    {
                        return false;
                    }

                    var body = new byte[Math.Min(size, 40)];
                    stream.ReadExactly(body, 0, Math.Min(size, 16));
                    format = new WavFormat(
                        BitConverter.ToUInt16(body, 0),
                        BitConverter.ToUInt16(body, 2),
                        BitConverter.ToInt32(body, 4),
                        BitConverter.ToUInt16(body, 14));
                    return true;
                }

                // 未知块：跳过（奇数长度要补齐一个字节）
                stream.Seek(size + (size % 2), SeekOrigin.Current);
            }
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}

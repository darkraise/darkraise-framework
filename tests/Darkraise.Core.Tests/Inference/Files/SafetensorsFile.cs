using System.Text;

namespace Darkraise.Tests.Inference.Files;

/// <summary>Writes safetensors files, also those that no reader accepts.</summary>
internal static class SafetensorsFile
{
    /// <summary>A file whose weights lie one after the other.</summary>
    public static byte[] Write(params (string Name, string Type, int[] Shape, byte[] Data)[] weights)
    {
        List<string> described = ["\"__metadata__\":{\"format\":\"pt\"}"];
        int begin = 0;
        foreach ((string name, string type, int[] shape, byte[] data) in weights)
        {
            described.Add(Weight(name, type, shape, begin, begin + data.Length));
            begin += data.Length;
        }

        return Raw($"{{{string.Join(',', described)}}}  ", [.. weights.SelectMany(weight => weight.Data)]);
    }

    public static string Weight(string name, string type, int[] shape, long begin, long end) =>
        $"\"{name}\":{{\"dtype\":\"{type}\",\"shape\":[{string.Join(',', shape)}],\"data_offsets\":[{begin},{end}]}}";

    public static byte[] Raw(string header, byte[] data)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(header);
        return [.. BitConverter.GetBytes((ulong)bytes.Length), .. bytes, .. data];
    }

    public static byte[] Index(params (string Weight, string File)[] places) =>
        Encoding.UTF8.GetBytes(
            $"{{\"metadata\":{{\"total_size\":1}},\"weight_map\":{{{string.Join(',', places.Select(p => $"\"{p.Weight}\":\"{p.File}\""))}}}}}"
        );
}

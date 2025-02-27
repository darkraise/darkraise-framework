using System;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Text;

public static class TextEncryptor
{
    public static string Encrypt(string toEncrypt, string key, bool hashKey = true)
    {
        byte[] keyArray;
        byte[] toEncryptArray = Encoding.UTF8.GetBytes(toEncrypt);

        keyArray = hashKey ? MD5.HashData(Encoding.UTF8.GetBytes(key)) : Encoding.UTF8.GetBytes(key);

        using var tdes = TripleDES.Create();
        tdes.Key = keyArray;

        using var cTransform = tdes.CreateEncryptor();
        byte[] resultArray = cTransform.TransformFinalBlock(toEncryptArray, 0, toEncryptArray.Length);

        return Convert.ToBase64String(resultArray, 0, resultArray.Length);
    }

    public static string Decrypt(string toDecrypt, string key, bool hashKey = true)
    {
        byte[] keyArray;
        byte[] toEncryptArray = Convert.FromBase64String(toDecrypt);

        keyArray = hashKey ? MD5.HashData(Encoding.UTF8.GetBytes(key)) : Encoding.UTF8.GetBytes(key);

        using var tdes = TripleDES.Create();
        tdes.Key = keyArray;
        using var cTransform = tdes.CreateDecryptor();
        byte[] resultArray = cTransform.TransformFinalBlock(toEncryptArray, 0, toEncryptArray.Length);

        return Encoding.UTF8.GetString(resultArray);
    }
}

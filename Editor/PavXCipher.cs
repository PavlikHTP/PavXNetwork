#if UNITY_EDITOR
using System;
using System.Security.Cryptography;
using System.Text;

// Encrypt-then-MAC. Callers authenticate header, IV and ciphertext before opening.
internal static class PavXCipher
{
    internal static byte[] Key(byte[] root,string purpose)
    {
        using var mac=new HMACSHA256(root);
        return mac.ComputeHash(Encoding.ASCII.GetBytes("PavX 15 "+purpose));
    }
    internal static byte[] Seal(byte[] key,byte[] input,int length)
    {
        using var aes=Aes.Create();
        aes.Mode=CipherMode.CBC;
        aes.Padding=PaddingMode.PKCS7;
        aes.Key=key;
        aes.GenerateIV();
        using var enc=aes.CreateEncryptor();
        var body=enc.TransformFinalBlock(input,0,length);
        var result=new byte[16+body.Length];
        Buffer.BlockCopy(aes.IV,0,result,0,16);
        Buffer.BlockCopy(body,0,result,16,body.Length);
        return result;
    }
    internal static byte[] Open(byte[] key,byte[] input,int offset,int length)
    {
        if(length<32 || length%16!=0)throw new FormatException("Invalid encrypted frame");
        using var aes=Aes.Create();
        aes.Mode=CipherMode.CBC;
        aes.Padding=PaddingMode.PKCS7;
        aes.Key=key;
        var iv=new byte[16];
        Buffer.BlockCopy(input,offset,iv,0,16);
        aes.IV=iv;
        using var dec=aes.CreateDecryptor();
        return dec.TransformFinalBlock(input,offset+16,length-16);
    }
}
#endif

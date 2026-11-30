using System.Security.Cryptography;
using WowDi.Research.Decomposition;
internal static class SourceIdentity
{
    internal static string Hash(LotSizingData m,int seed)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(long n){Span<byte> buf=stackalloc byte[8];System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(buf,n);hash.AppendData(buf);}
        foreach(long n in new long[]{m.P,m.T,m.R,seed,LotSizingData.M})Append(n);
        foreach(var a in new[]{m.D,m.Unit,m.Hold,m.Setup,m.A,m.B,m.Cap}){Append(a.GetLength(0));Append(a.GetLength(1));foreach(long n in a)Append(n);}
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}

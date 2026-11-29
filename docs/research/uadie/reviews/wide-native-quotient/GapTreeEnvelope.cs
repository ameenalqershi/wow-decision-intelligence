using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
internal record GapTreePacket(IntegralMatrix Source,GapTreeProof Proof);
internal static class GapTreeEnvelope
{
    internal const int MaxBytes=262144,MaxTokens=20000,MaxDepth=24;
    private static readonly JsonSerializerOptions Options=new(CertifiedQuotient.Json){
        MaxDepth=MaxDepth,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,PropertyNameCaseInsensitive=false
    };
    internal static GapTreePacket Read(Stream source){
        var bytes=new byte[MaxBytes+1];int length=0;
        while(length<bytes.Length){int count=source.Read(bytes,length,bytes.Length-length);if(count==0)break;length+=count;}
        if(length==0||length>MaxBytes)throw new ArgumentException("packet size");
        var span=bytes.AsSpan(0,length);
        // Reject invalid UTF-8 explicitly, including string payloads.
        _=new UTF8Encoding(false,true).GetCharCount(span);
        var reader=new Utf8JsonReader(span,new JsonReaderOptions{MaxDepth=MaxDepth});
        var stack=new Stack<HashSet<string>?>();int tokens=0;
        while(reader.Read()){
            if(++tokens>MaxTokens)throw new ArgumentException("token limit");
            switch(reader.TokenType){
                case JsonTokenType.StartObject:stack.Push(new(StringComparer.Ordinal));break;
                case JsonTokenType.StartArray:stack.Push(null);break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:stack.Pop();break;
                case JsonTokenType.PropertyName:
                    if(reader.ValueSpan.Length>128||stack.Peek()==null||!stack.Peek()!.Add(reader.GetString()!))throw new ArgumentException("duplicate/long property");
                    break;
                case JsonTokenType.String:
                    if(reader.ValueSpan.Length>16384)throw new ArgumentException("string limit");
                    break;
            }
        }
        var packet=JsonSerializer.Deserialize<GapTreePacket>(span,Options)??throw new ArgumentException("packet");
        if(packet.Source==null||packet.Proof==null||packet.Source.N<1||packet.Source.N>256||packet.Proof.Tree==null||packet.Proof.Tree.Length>GapCertifiedTree.MaxNodes)throw new ArgumentException("shape");
        GapCertifiedTree.Verify(packet.Source,packet.Proof);return packet;
    }
    private static GapTreePacket FromLine(string l,string key){
        using var doc=JsonDocument.Parse(l);
        var m=doc.RootElement.GetProperty("m").Deserialize<IntegralMatrix>(CertifiedQuotient.Json)!;
        var p=doc.RootElement.GetProperty(key).Deserialize<GapTreeProof>(CertifiedQuotient.Json)!;
        return new(m,p);
    }
    internal static void Audit(string audit,string study){
        int accepted=0,formal=0,partial=0,rejected=0,maxBytes=0;
        foreach(var file in new[]{audit,study}){
            foreach(string l in File.ReadLines(file)){
                using var doc=JsonDocument.Parse(l);var e=doc.RootElement;
                if(e.TryGetProperty("kind",out var kind)&&kind.GetString()!="case")continue;
                var keys=file==audit?new[]{"p","small","stop"}:new[]{"p"};
                foreach(string key in keys){
                    var packet=FromLine(l,key);var bytes=JsonSerializer.SerializeToUtf8Bytes(packet,Options);
                    using var stream=new MemoryStream(bytes);var restored=Read(stream);
                    if(restored.Proof.Lower!=packet.Proof.Lower||restored.Proof.Upper!=packet.Proof.Upper)throw new Exception("packet replay");
                    accepted++;if(restored.Proof.Lower==restored.Proof.Upper)formal++;else partial++;
                    maxBytes=Math.Max(maxBytes,bytes.Length);
                    if(key!="p")continue;
                    void Reject(byte[] bad){bool ok=false;try{using var input=new MemoryStream(bad);Read(input);}catch{ok=true;}if(!ok)throw new Exception("accepted hostile packet");rejected++;}
                    string json=Encoding.UTF8.GetString(bytes);
                    Reject(Encoding.UTF8.GetBytes("{\"Source\":null,"+json[1..]));
                    Reject(Encoding.UTF8.GetBytes("{\"Unexpected\":0,"+json[1..]));
                    Reject(bytes[..^1]);
                    Reject(JsonSerializer.SerializeToUtf8Bytes(packet with{Proof=packet.Proof with{Digest="wrong"}},Options));
                    Reject(JsonSerializer.SerializeToUtf8Bytes(packet with{Proof=packet.Proof with{Tree=[2]}},Options));
                }
            }
        }
        void RejectGlobal(byte[] bad){bool ok=false;try{using var input=new MemoryStream(bad);Read(input);}catch{ok=true;}if(!ok)throw new Exception("accepted global attack");rejected++;}
        RejectGlobal(new byte[MaxBytes+1]);
        RejectGlobal(Encoding.UTF8.GetBytes(new string('[',MaxDepth+1)+new string(']',MaxDepth+1)));
        RejectGlobal(Encoding.UTF8.GetBytes("["+string.Join(",",Enumerable.Repeat("0",MaxTokens+1))+"]"));
        RejectGlobal([123,34,255,34,58,48,125]);
        RejectGlobal(Encoding.UTF8.GetBytes("{\"Source\":null,\"Proof\":{\"Tree\":\"!!!\"}}"));
        Console.WriteLine(JsonSerializer.Serialize(new{accepted,formal,partial,rejected,maxBytes,valid=true}));
    }
}

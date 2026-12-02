using System.Net;
using System.Text;
using System.Text.Json;
using Startwerk;

int checks=0;
void Check(bool ok,string message)
{
    if(!ok)throw new Exception(message);
    Console.WriteLine("PASS: "+message);checks++;
}
HttpResponseMessage Reply(string json)=>new(HttpStatusCode.OK){Content=new StringContent(json,Encoding.UTF8,"application/json")};
if(args.Length==1&&args[0]=="--live")
{
    Check(await LocalAssistant.IsReady(),"real local model is ready");
    var report=WebsiteSafety.Load(Path.Combine(Updates.StateDirectory,"websites.json"));
    string answer=await LocalAssistant.Diagnose(LocalAssistant.WebsiteContext(report),
        "Erkläre die drei Hauptseiten und die geprüften Alternativen.");
    Check(answer.Length>30,"real local model returns a diagnosis");
    Console.WriteLine(answer);
    return;
}
int requests=0;
bool fixedEndpoint=true,requestOptions=false;
using(var client=new HttpClient(new Fixture(async (request,token)=>
{
    requests++;
    fixedEndpoint&=request.RequestUri!.Host=="127.0.0.1"&&request.RequestUri.Port==11434;
    if(request.RequestUri.AbsolutePath=="/api/show")return Reply("""{"details":{"parameter_size":"4B"}}""");
    var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
    var root=json.RootElement;
    requestOptions=root.GetProperty("model").GetString()=="qwen3:4b"&&!root.GetProperty("stream").GetBoolean()
        &&!root.GetProperty("think").GetBoolean()&&root.GetProperty("prompt").GetString()!.Length<12000;
    return Reply("""{"done":true,"response":"Die Hauptseite lehnt die Abfrage ab. Die geprüfte Alternative ist erreichbar."}""");
})))
{
    string answer=await LocalAssistant.Diagnose(new string('x',20000),"Erkläre",transport:client);
    Check(requests==2&&fixedEndpoint,"readiness and inference use fixed loopback endpoints");
    Check(requestOptions&&answer.Contains("Alternative"),"request uses the local model and bounded diagnostic context");
}
using(var client=new HttpClient(new Fixture((_,_)=>Task.FromResult(Reply("""{"remote_host":"https://cloud.example","remote_model":"model"}""")))))
    Check(!await LocalAssistant.IsReady(transport:client),"cloud-backed model metadata is rejected");
using(var client=new HttpClient(new Fixture((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.TemporaryRedirect){Headers={Location=new Uri("https://example.com")}}))))
    Check(!await LocalAssistant.IsReady(transport:client),"redirect response is not accepted as a local model");
requests=0;
using(var client=new HttpClient(new Fixture((_,_)=>
{
    requests++;
    return Task.FromResult(Reply(requests==1?"""{"details":{}}""":"""{"done":false,"response":"partial"}"""));
})))
{
    bool rejected=false;
    try{await LocalAssistant.Diagnose("Kontext","Frage",transport:client);}
    catch(IOException){rejected=true;}
    Check(rejected,"incomplete model output is not presented as a completed diagnosis");
}
using(var cancellation=new CancellationTokenSource())
using(var client=new HttpClient(new Fixture(async(_,token)=>{await Task.Delay(Timeout.Infinite,token);return Reply("{}");})))
{
    cancellation.CancelAfter(50);
    bool cancelled=false;
    try{await LocalAssistant.Diagnose("Kontext","Frage",cancellation.Token,client);}
    catch(OperationCanceledException){cancelled=true;}
    Check(cancelled,"cancellation interrupts a local request");
}
var now=DateTime.UtcNow;
var reportFixture=new WebsiteReport(now,[
    new("MX","MX",WebsiteSafety.Start("MX"),null,now,"Restricted","Anfrage abgelehnt"){AlternativeAddress="https://rsync-mxlinux.org/MX/Final/"},
    new("Ubuntu","Ubuntu",WebsiteSafety.Start("Ubuntu"),null,now,"Verified","HTTPS geprüft")]);
string fingerprint=LocalAssistant.Fingerprint(reportFixture);
Check(fingerprint==LocalAssistant.Fingerprint(reportFixture with{CompletedUtc=now.AddMinutes(5)}),"unchanged reports keep the same diagnosis fingerprint");
Check(fingerprint!=LocalAssistant.Fingerprint(reportFixture with{Results=reportFixture.Results.Select(row=>row.Provider=="MX"?row with{Message="Zeitüberschreitung"}:row).ToArray()}),"changed error cause triggers a new fingerprint");
string context=LocalAssistant.WebsiteContext(reportFixture);
Check(context.Contains("rsync-mxlinux.org")&&!context.Contains("ubuntu.com"),"context concentrates on problem pages and verified alternatives");
Console.WriteLine(checks+" local assistant checks passed.");

sealed class Fixture(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> reply):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token)=>reply(message,token);
}

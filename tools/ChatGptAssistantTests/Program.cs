using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Startwerk;

int checks=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);checks++;}
void Reject(Action action,string label){bool rejected=false;try{action();}catch(IOException){rejected=true;}Check(rejected,label);}
using var rsa=RSA.Create(2048);using var other=RSA.Create(2048);
var parameters=rsa.ExportParameters(false);
string jwks=JsonSerializer.Serialize(new{keys=new[]{new{kty="RSA",kid="fixture",use="sig",alg="RS256",n=Base64UrlEncoder.Encode(parameters.Modulus),e=Base64UrlEncoder.Encode(parameters.Exponent)}}});
string Token(string issuer="https://auth.openai.com",string audience="oaiapp_fixture",string nonce="nonce",string subject="person",bool expired=false,RSA? signer=null)
{
    var claims=new[]{new Claim("sub",subject),new Claim("email","fixture@example.invalid"),new Claim("nonce",nonce)};
    var jwt=new JwtSecurityToken(issuer,audience,claims,DateTime.UtcNow.AddMinutes(-20),DateTime.UtcNow.AddMinutes(expired?-10:10),new SigningCredentials(new RsaSecurityKey(signer??rsa){KeyId="fixture"},SecurityAlgorithms.RsaSha256));
    return new JwtSecurityTokenHandler().WriteToken(jwt);
}
Check(ChatGptAssistant.ValidateIdentity(Token(),"oaiapp_fixture","nonce",jwks).Subject=="person","signed identity is accepted");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(issuer:"https://wrong.invalid"),"oaiapp_fixture","nonce",jwks),"wrong issuer is rejected");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(audience:"another-client"),"oaiapp_fixture","nonce",jwks),"wrong OAuth client is rejected");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(nonce:"other"),"oaiapp_fixture","nonce",jwks),"wrong nonce is rejected");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(expired:true),"oaiapp_fixture","nonce",jwks),"expired identity is rejected");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(signer:other),"oaiapp_fixture","nonce",jwks),"wrong signing key is rejected");
Reject(()=>ChatGptAssistant.ValidateIdentity(Token(),"oaiapp_fixture",null,jwks,"another-person"),"returning sign-in cannot switch identity");
Check(ChatGptAssistant.ValidateIdentity(Token(),"oaiapp_fixture",null,jwks,"person").Email=="fixture@example.invalid","refresh identity remains bound to its account");
Check(ChatGptAssistant.HasPlanScope("openid resource.invoke chatgpt.tokens.use.direct"),"explicit plan permission is recognized");
Check(!ChatGptAssistant.HasPlanScope("openid profile email resource.invoke")&&!ChatGptAssistant.HasPlanScope("chatgpt.tokens.use.direct"),"identity sign-in alone never enables inference");
Check(ChatGptAssistant.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")=="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM","PKCE matches the RFC 7636 test vector");
string authorize=ChatGptAssistant.AuthorizeUri("urn:uuid:fixture","http://127.0.0.1:12345/auth/callback","state","nonce","verifier");
Check(authorize.StartsWith("https://auth.openai.com/api/accounts/authorize?")&&authorize.Contains("client_id=dynamic_agent_client")&&authorize.Contains("agent_name_hint=Startwerk")&&authorize.Contains("code_challenge_method=S256"),"new sign-in uses official dynamic registration and PKCE");
string returning=ChatGptAssistant.AuthorizeUri("urn:uuid:fixture","http://127.0.0.1:12345/auth/callback","state","nonce","verifier",new(){ClientId="oaiapp_fixture",IdToken="retained-id"});
Check(returning.Contains("client_id=oaiapp_fixture")&&!returning.Contains("agent_name_hint")&&returning.Contains("id_token_hint=retained-id"),"returning sign-in reuses its issued registration");
Check(ChatGptAssistant.Callback("/auth/callback?state=expected&code=abc&client_id=oaiapp_fixture","expected")["code"]=="abc","valid loopback callback is accepted");
Reject(()=>ChatGptAssistant.Callback("/auth/callback?state=other&code=abc","expected"),"callback state mismatch is rejected");
Reject(()=>ChatGptAssistant.Callback("/auth/callback?state=expected&state=expected&code=abc","expected"),"duplicate callback parameters are rejected");
Reject(()=>ChatGptAssistant.Callback("/other?state=expected&code=abc","expected"),"unexpected callback path is rejected");
string StreamEvent(string type,string? text=null)=>"data: "+JsonSerializer.Serialize(text is null?new Dictionary<string,string>{{"type",type}}:new(){{"type",type},{"delta",text}})+"\n\n";
async Task<string> Answer(string events,CancellationToken token=default){using var stream=new MemoryStream(Encoding.UTF8.GetBytes(events));return await ChatGptAssistant.ReadAnswer(stream,token);}
Check(await Answer(StreamEvent("response.output_text.delta","Erste ")+StreamEvent("response.output_text.delta","Diagnose.")+StreamEvent("response.completed"))=="Erste Diagnose.","streamed text is returned only after completion");
foreach(string ending in new[]{"","response.incomplete","response.failed","error"})
{
    bool rejected=false;try{await Answer(StreamEvent("response.output_text.delta","partial")+(ending.Length==0?"":StreamEvent(ending)));}catch(IOException){rejected=true;}
    Check(rejected,"unfinished stream is rejected: "+(ending.Length==0?"connection ended":ending));
}
using(var cancellation=new CancellationTokenSource())
{
    cancellation.Cancel();bool cancelled=false;try{await Answer(StreamEvent("response.completed"),cancellation.Token);}catch(OperationCanceledException){cancelled=true;}
    Check(cancelled,"cancellation stops response reading");
}
string fixtureFolder=Path.Combine(Path.GetTempPath(),"Startwerk-ChatGptTests-"+Guid.NewGuid().ToString("N"));
var store=new ChatGptStore(fixtureFolder);var saved=new ChatGptState{Accounts=[new(){ClientId="fixture",Subject="person",AccessToken="test-secret-only",RefreshToken="test-refresh-only"}]};
using(var gate=await store.Lock(default))store.Save(saved);
Check(store.Load().HostId==saved.HostId&&store.Load().Accounts[0].AccessToken=="test-secret-only","DPAPI account storage preserves host and credentials");
string file=Path.Combine(fixtureFolder,"chatgpt-auth.bin");
Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("test-secret-only"),"credential file does not contain plaintext tokens");
using(var gate=await store.Lock(default))
using(var cancellation=new CancellationTokenSource(100))
{
    bool cancelled=false;try{using var otherLock=await store.Lock(cancellation.Token);}catch(OperationCanceledException){cancelled=true;}
    Check(cancelled,"concurrent credential refresh waits on the file lock and can be cancelled");
}
const string permission="openid resource.invoke chatgpt.tokens.use.direct";
const string catalog="""{"models":[{"slug":"fixture-model","display_name":"Fixture","visibility":"list"},{"slug":"hidden","display_name":"Hidden","visibility":"hidden"}]}""";
HttpResponseMessage Reply(string json,HttpStatusCode code=HttpStatusCode.OK)=>new(code){Content=new StringContent(json,Encoding.UTF8,"application/json")};
void Reset(bool expired=true)
{
    saved.Accounts=[new(){ClientId="oaiapp_fixture",Subject="person",AccessToken="old-access",RefreshToken="old-refresh",Scope=permission,ExpiresUtc=DateTime.UtcNow.AddMinutes(expired?-5:10)},new(){ClientId="another-client",Subject="another-person",AccessToken="separate-access"}];
    saved.Active=saved.Accounts[0].Key;store.Save(saved);
}
Reset();bool refreshForm=false,newAuthorization=false;int refreshes=0;
var network=new ChatGptAssistant(store,()=>new HttpClient(new Fixture(async(request,token)=>
{
    if(request.RequestUri!.AbsolutePath.EndsWith("/oauth/token"))
    {
        refreshes++;string form=WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync(token));
        refreshForm=request.RequestUri.AbsoluteUri=="https://auth.openai.com/api/accounts/oauth/token"&&form.Contains("grant_type=refresh_token")&&form.Contains("client_id=oaiapp_fixture")&&form.Contains("resource=https://api.openai.com/v1")&&!form.Contains("scope=");
        return Reply("""{"access_token":"new-access","refresh_token":"new-refresh","token_type":"Bearer","expires_in":3600,"scope":"openid resource.invoke chatgpt.tokens.use.direct"}""");
    }
    newAuthorization=request.RequestUri.AbsoluteUri=="https://api.openai.com/v1/models"&&request.Headers.Authorization?.Parameter=="new-access";
    return Reply(catalog);
})));
var choices=await network.Models(saved.Active,default);
Check(refreshes==1&&refreshForm&&newAuthorization,"refresh uses the issued client, resource and rotated access token");
Check(store.Load().Accounts[0].RefreshToken=="new-refresh"&&store.Load().Accounts[1].AccessToken=="separate-access","rotated tokens are saved without touching another account");
Check(choices.Count==1&&choices[0].Slug=="fixture-model","account model picker excludes hidden models");
Reset();
network=new(store,()=>new HttpClient(new Fixture((_,_)=>Task.FromResult(Reply("{}",HttpStatusCode.ServiceUnavailable)))));
try{await network.Models(saved.Active,default);}catch(IOException){}
Check(store.Load().Accounts[0].RefreshToken=="old-refresh","temporary server errors preserve the renewable session");
Reset();
network=new(store,()=>new HttpClient(new Fixture((_,_)=>Task.FromResult(Reply("{}",HttpStatusCode.BadRequest)))));
try{await network.Models(saved.Active,default);}catch(IOException){}
Check(!store.Load().Accounts[0].Connected&&store.Load().Accounts[0].ClientId=="oaiapp_fixture"&&store.Load().HostId==saved.HostId,"invalid refresh clears tokens and preserves registration and host");
Reset();
network=new(store,()=>new HttpClient(new Fixture((_,_)=>Task.FromResult(Reply("""{"access_token":"new-access","refresh_token":"new-refresh","token_type":"Bearer","expires_in":3600,"scope":"openid"}""")))));
try{await network.Models(saved.Active,default);}catch(IOException){}
Check(!store.Load().Accounts[0].Connected,"removed plan permission blocks inference after refresh");
Reset(false);int posts=0;bool supportedRequest=false,fixedEndpoints=true;
network=new(store,()=>new HttpClient(new Fixture(async(request,token)=>
{
    fixedEndpoints&=request.RequestUri!.Scheme=="https"&&request.RequestUri.Host=="api.openai.com";
    if(request.Method==HttpMethod.Get)return Reply(catalog);
    posts++;using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));var root=body.RootElement;
    supportedRequest=request.RequestUri.AbsolutePath=="/v1/responses"&&request.Headers.Authorization?.Parameter=="old-access"
        &&!root.GetProperty("store").GetBoolean()&&root.GetProperty("stream").GetBoolean()&&root.EnumerateObject().Count()==5
        &&root.GetProperty("input").ValueKind==JsonValueKind.Array&&root.GetProperty("input")[0].GetProperty("role").GetString()=="user"
        &&root.GetProperty("input")[0].GetProperty("content").GetString()!.Length<12000;
    return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(StreamEvent("response.output_text.delta","Die geprüfte Alternative ist erreichbar.")+StreamEvent("response.completed"),Encoding.UTF8,"text/event-stream")};
})));
Check((await network.Diagnose(saved.Active,new("fixture-model","Fixture"),new string('x',20000),"Erkläre",default)).Contains("Alternative")&&supportedRequest&&fixedEndpoints,"diagnosis uses the official endpoint and supported nonstored streaming payload");
bool denied=false;try{await network.Diagnose(saved.Active,new("unknown","Unknown"),"context","question",default);}catch(IOException){denied=true;}
Check(denied&&posts==1,"unavailable models cannot start a response request");
Reset(false);network=new(store,()=>new HttpClient(new Fixture((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.TemporaryRedirect){Headers={Location=new Uri("https://other.invalid")}}))));
denied=false;try{await network.Models(saved.Active,default);}catch(IOException){denied=true;}
Check(denied,"redirect responses cannot become a model catalog");
Reset(false);int revocations=0;bool revokeForm=false;
network=new(store,()=>new HttpClient(new Fixture(async(request,token)=>
{
    revocations++;string form=WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync(token));
    revokeForm=request.RequestUri!.AbsoluteUri=="https://auth.openai.com/api/accounts/oauth/revoke"&&form.Contains("token=old-refresh")&&form.Contains("token_type_hint=refresh_token")&&form.Contains("client_id=oaiapp_fixture");
    return Reply("",revocations==1?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK);
})));
Check(await network.SignOut(saved.Active,default)&&revocations==2&&revokeForm,"sign-out retries revocation and sends the refresh token only in the request body");
Check(!store.Load().Accounts[0].Connected&&store.Load().Accounts[0].ClientId=="oaiapp_fixture"&&store.Load().Accounts[1].AccessToken=="separate-access","sign-out removes selected credentials while retaining account mappings");
Reset(false);network=new(store,()=>new HttpClient(new Fixture((_,_)=>Task.FromResult(Reply("",HttpStatusCode.ServiceUnavailable)))));
Check(!await network.SignOut(saved.Active,default)&&!store.Load().Accounts[0].Connected,"unconfirmed remote revocation is reported while local credentials are cleared");
File.WriteAllBytes(file,[1,2,3]);Reject(()=>store.Load(),"corrupted credential storage is rejected without reset");
File.Delete(file);File.Delete(Path.Combine(fixtureFolder,"chatgpt-auth.lock"));Directory.Delete(fixtureFolder);
Console.WriteLine(checks+" ChatGPT authentication and response checks passed.");

sealed class Fixture(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>send(request,token);
}

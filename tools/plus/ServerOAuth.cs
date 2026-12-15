using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MoscoGame.Plus;

internal sealed partial class OpenAiPlan
{
    internal sealed record Challenge(string Address,string State,string Nonce,string Verifier,string? Client,string Url);

    internal static Challenge BeginServerLogin(string host,int port,string? client)
    {
        if (port is <1024 or >65535) throw new InvalidOperationException();
        var address=$"http://127.0.0.1:{port}/auth/callback";
        var state=Encode(RandomNumberGenerator.GetBytes(32));
        var nonce=Encode(RandomNumberGenerator.GetBytes(32));
        var verifier=Encode(RandomNumberGenerator.GetBytes(48));
        return new(address,state,nonce,verifier,client,AuthorizeUrl(host,client,nonce,state,verifier,true,address));
    }

    // The local helper receives only the browser redirect. The verifier, exchange
    // and refresh credentials stay on this self-hosted installation.
    internal async Task<(Session Session,string Subject)> FinishServerLogin(Challenge login,
        string state,string code,string client,CancellationToken ct)
    {
        if (state==null || !MatchesSecret(state,login.State) || code is not {Length: >0 and <=4096} ||
            !SafeIdentifier(client) || client==DynamicClient || (login.Client!=null && client!=login.Client))
            throw new InvalidOperationException();
        using var configuration=await ReadJsonAsync(Issuer+"/.well-known/openid-configuration",ct);
        if (String(configuration.RootElement,"issuer")!=Issuer) throw new InvalidOperationException();
        var keys=IssuerEndpoint(configuration.RootElement,"jwks_uri");
        var revoke=IssuerEndpoint(configuration.RootElement,"revocation_endpoint");
        using var form=new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["grant_type"]="authorization_code", ["code"]=code, ["client_id"]=client,
            ["code_verifier"]=login.Verifier, ["redirect_uri"]=login.Address, ["resource"]=Resource
        });
        using var response=await http.PostAsync(Issuer+"/api/accounts/oauth/token",form,ct);
        await RequireSuccessAsync(response,"Autorizzazione",ct);
        using var json=await ReadContentAsync(response,ct);
        var body=json.RootElement;
        var session=new Session(client,String(body,"access_token")??"",String(body,"refresh_token")??"",
            revoke,Expiration(body));
        try
        {
            var subject=await VerifyIdentityAsync(String(body,"id_token")??"",keys,login.Nonce,client,ct);
            var scopes=String(body,"scope")?.Split(' ')??[];
            if (!scopes.Contains("chatgpt.tokens.use.direct") || !scopes.Contains("resource.invoke"))
                throw new PlanError(422,"Il piano ChatGPT non ha concesso i permessi di generazione richiesti.");
            if (session.Access.Length==0 || session.Refresh.Length==0 ||
                !string.Equals(String(body,"token_type"),"Bearer",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException();
            return (session,subject);
        }
        catch
        {
            await RevokeAsync(session);
            throw;
        }
    }
}

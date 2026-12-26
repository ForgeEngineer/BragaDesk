using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace BragaDesk.Infrastructure.Mail;

/// <summary>
/// The normal certificate checks: a trusted issuer, the right name, not expired, not revoked. There is no setting that loosens
/// them. As in browsers, not being able to ASK whether a certificate was revoked is not a reason to refuse it.
/// </summary>
public class MailTrust
{
    public virtual bool Accepts(X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors) =>
        errors == SslPolicyErrors.None
        || (errors == SslPolicyErrors.RemoteCertificateChainErrors
            && chain is { ChainStatus.Length: > 0 }
            && chain.ChainStatus.All(s => (s.Status & ~(X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation)) == 0));
}

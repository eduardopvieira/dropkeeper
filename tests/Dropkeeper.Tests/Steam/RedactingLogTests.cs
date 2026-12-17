using Dropkeeper.Core.Steam;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Dropkeeper.Tests.Steam;

public class RedactingLogTests
{
    [Fact]
    public void RedactingLog_HidesRegisteredSecretAndJwt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dropkeeper-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            var secret = "plain-secret-" + Guid.NewGuid().ToString("N");
            const string jwt = "eyJhbGciOiJFZERTQSJ9.eyJzdWIiOiI3NjU2MTE5OCJ9.c2lnbmF0dXJl";
            RedactingLog.RegisterSecret(secret);
            ILogger log = new RedactingLog(dir);

            log.LogInformation("refresh={Secret} access={Jwt} app=570", secret, jwt);
            log.LogError(new InvalidOperationException("boom " + secret), "failed");

            var text = File.ReadAllText(Path.Combine(dir, "dropkeeper.log"));
            Assert.DoesNotContain(secret, text);
            Assert.DoesNotContain("eyJ", text);
            Assert.Contains("refresh=*** access=*** app=570", text);
            Assert.Contains("boom ***", text);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}

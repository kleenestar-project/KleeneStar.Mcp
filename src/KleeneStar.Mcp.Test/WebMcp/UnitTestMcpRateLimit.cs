using KleeneStar.Core;
using KleeneStar.Mcp.Test.Fixture;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using Microsoft.Extensions.Configuration;
using System.Text;
using System.Text.Json;
using WebExpress.WebCore.WebMessage;
using Endpoint = KleeneStar.Mcp.WWW.Api._1_.Mcp.Index;

namespace KleeneStar.Mcp.Test.WebMcp
{
    /// <summary>
    /// Tests of the limit of requests per access token.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestMcpRateLimit
    {
        /// <summary>
        /// Sends a message to the endpoint, behind the check of the token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="body">The message, or <see langword="null"/> for the list of tools.</param>
        /// <returns>The response.</returns>
        private static Response Post(AccessToken token, byte[] body = null)
        {
            body ??= Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

            using (CoreHub.SessionManager.BeginIdentity(McpHubFixture.UserId))
            {
                return (Response)Endpoint.Answer(body, _ => null, null, McpHubFixture.UserId, token);
            }
        }

        /// <summary>
        /// Returns a moment.
        /// </summary>
        /// <param name="seconds">The seconds since the clock started.</param>
        /// <returns>The moment.</returns>
        private static TimeSpan At(double seconds)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        /// <summary>
        /// The endpoint refuses what exceeds the limit with 429 and says when to come back;
        /// another token of the same account is not affected.
        /// </summary>
        [Fact]
        public void TooManyRequests_AreRefused()
        {
            McpHubFixture.Initialize(nameof(TooManyRequests_AreRefused));
            McpHub.Settings.MaxRequestsPerMinute = 3;

            AccessToken token = McpHubFixture.Token(McpHubFixture.AllScopes, Guid.NewGuid()), other = McpHubFixture.Token(McpHubFixture.AllScopes, Guid.NewGuid());

            for (var i = 0; i < 3; i++)
            {
                Assert.Equal(200, Post(token).Status);
            }

            var refused = Post(token);

            Assert.Equal(429, refused.Status);
            Assert.InRange(int.Parse(refused.Header.CustomHeader["Retry-After"]), 1, 60);
            Assert.Equal("application/json", refused.Header.ContentType);
            Assert.Equal(-32000, JsonDocument.Parse((byte[])refused.Content).RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Equal(200, Post(other).Status);
        }

        /// <summary>
        /// A refused request changes nothing.
        /// </summary>
        [Fact]
        public void RefusedRequest_RunsNoTool()
        {
            McpHubFixture.Initialize(nameof(RefusedRequest_RunsNoTool));
            McpHub.Settings.MaxRequestsPerMinute = 1;

            var token = McpHubFixture.Token(McpHubFixture.AllScopes, Guid.NewGuid());
            var create = Encoding.UTF8.GetBytes("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"create_object","arguments":{"workspace":"DEV","class":"Ticket","summary":"New"}}}""");

            Assert.Equal(200, Post(token, create).Status);
            Assert.Equal(429, Post(token, create).Status);
            Assert.Equal(1, McpHubFixture.Call("search_objects", new { wql = "Summary = 'New'" }).Result.GetProperty("total").GetInt32());
        }

        /// <summary>
        /// Messages that are refused for another reason count as well: invalid and oversized ones.
        /// </summary>
        [Fact]
        public void EveryMessage_Counts()
        {
            McpHubFixture.Initialize(nameof(EveryMessage_Counts));
            McpHub.Settings.MaxRequestsPerMinute = 2;
            McpHub.Settings.MaxAttachmentKilobytes = 0;

            var token = McpHubFixture.Token(McpHubFixture.AllScopes, Guid.NewGuid());

            Assert.Equal(400, Post(token, "{"u8.ToArray()).Status);
            Assert.Equal(413, Post(token, new byte[McpHub.Settings.MaxBodyBytes + 1]).Status);
            Assert.Equal(429, Post(token).Status);
        }

        /// <summary>
        /// The minute slides: a request is let in again as soon as the oldest one is a minute
        /// old, and refused ones do not put that off.
        /// </summary>
        [Fact]
        public void Window_Slides()
        {
            var limiter = new McpRateLimiter();
            var token = Guid.NewGuid();

            Assert.Null(limiter.Take(token, 2, At(100)));
            Assert.Null(limiter.Take(token, 2, At(130)));
            Assert.Equal(At(20), limiter.Take(token, 2, At(140)));
            Assert.Equal(At(0.5), limiter.Take(token, 2, At(159.5)));
            Assert.Null(limiter.Take(Guid.NewGuid(), 2, At(159.5)));
            Assert.Null(limiter.Take(token, 2, At(160)));
            Assert.Equal(At(30), limiter.Take(token, 2, At(160)));
            Assert.Null(limiter.Take(token, 2, At(400)));
        }

        /// <summary>
        /// Requests at the same time do not pass the limit together.
        /// </summary>
        [Fact]
        public void ParallelRequests_StayWithinTheLimit()
        {
            var limiter = new McpRateLimiter();
            var token = Guid.NewGuid();
            var admitted = 0;

            Parallel.For(0, 500, _ =>
            {
                if (limiter.Take(token, 50, At(100)) is null)
                {
                    Interlocked.Increment(ref admitted);
                }
            });

            Assert.Equal(50, admitted);
        }

        /// <summary>
        /// The limit is on as shipped, and the installation changes it or turns it off.
        /// </summary>
        [Fact]
        public void Limit_IsConfigurable()
        {
            static McpSettings Read(string value) => McpSettings.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string> { ["MaxRequestsPerMinute"] = value }).Build());

            Assert.Equal(120, McpSettings.From(null).MaxRequestsPerMinute);
            Assert.Equal(30, Read("30").MaxRequestsPerMinute);

            var limiter = new McpRateLimiter();
            var token = Guid.NewGuid();

            Assert.All(Enumerable.Range(0, 1000), _ => Assert.Null(limiter.Take(token, Read("0").MaxRequestsPerMinute, At(100))));
        }
    }
}

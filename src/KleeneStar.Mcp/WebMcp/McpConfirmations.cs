using KleeneStar.Core;
using KleeneStar.Model;
using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// The confirmations of critical calls. One is signed and bound to the account, the token,
    /// the tool, its arguments and the state the preview was worked out on; it lasts five
    /// minutes and is good for one use.
    /// </summary>
    /// <remarks>
    /// It proves that the impact was worked out and returned, not that a person read it.
    /// </remarks>
    public static class McpConfirmations
    {
        /// <summary>
        /// How long a confirmation is valid.
        /// </summary>
        public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

        private static readonly byte[] _fallback = RandomNumberGenerator.GetBytes(32);

        /// <summary>
        /// Issues a confirmation.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="call">The call that was previewed.</param>
        /// <param name="state">The state the preview was worked out on.</param>
        /// <param name="now">The current time.</param>
        /// <returns>The confirmation.</returns>
        public static string Issue(IMcpTool tool, McpCall call, string state, DateTime now)
        {
            var content = JsonSerializer.SerializeToUtf8Bytes(new Ticket(Guid.NewGuid(), now.Add(Lifetime), Bind(tool, call, state)));

            return Encode(content) + "." + Encode(Sign(content));
        }

        /// <summary>
        /// Uses a confirmation.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="call">The call that carries it.</param>
        /// <param name="state">The state as it is now.</param>
        /// <param name="now">The current time.</param>
        /// <exception cref="McpToolException">The confirmation is not valid for this call.</exception>
        public static void Redeem(IMcpTool tool, McpCall call, string state, DateTime now)
        {
            var ticket = Open(call.Confirmation) ?? throw new McpToolException("The confirmation is not valid. Call the tool without it to get a new one.");

            if (ticket.Expires < now)
            {
                throw new McpToolException("The confirmation has expired. Call the tool without it to get a new one.");
            }

            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(ticket.Binding), Encoding.ASCII.GetBytes(Bind(tool, call, state))))
            {
                throw new McpToolException("The confirmation belongs to another call, or the objects were changed since. Call the tool without it to see the impact as it is now.");
            }

            if (!ModelHub.TryUseMcpConfirmation(ticket.Id, ticket.Expires, now))
            {
                throw new McpToolException("The confirmation was already used.");
            }
        }

        /// <summary>
        /// Reads a confirmation this installation signed.
        /// </summary>
        /// <param name="text">The confirmation.</param>
        /// <returns>The content, or <see langword="null"/>.</returns>
        private static Ticket Open(string text)
        {
            var parts = (text ?? string.Empty).Split('.');

            if (parts.Length != 2)
            {
                return null;
            }

            try
            {
                var content = Decode(parts[0]);

                return CryptographicOperations.FixedTimeEquals(Sign(content), Decode(parts[1]))
                    ? JsonSerializer.Deserialize<Ticket>(content)
                    : null;
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Folds everything a confirmation is bound to into one value.
        /// </summary>
        /// <param name="tool">The tool.</param>
        /// <param name="call">The call.</param>
        /// <param name="state">The state.</param>
        /// <returns>The value.</returns>
        private static string Bind(IMcpTool tool, McpCall call, string state)
        {
            var text = JsonSerializer.Serialize(new[] { call.IdentityId.ToString("N"), call.Token?.Id.ToString("N"), tool.Name, call.Canonical(), state });

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        /// <summary>
        /// Signs a confirmation with a key derived from the installation's signing key, which
        /// all replicas share.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <returns>The signature.</returns>
        private static byte[] Sign(byte[] content)
        {
            var configured = CoreHub.HttpServerContext?.Configuration?["WebExpress:Authentication:SigningKey"];
            var master = string.IsNullOrWhiteSpace(configured) ? _fallback : Encoding.UTF8.GetBytes(configured.Trim());

            return HMACSHA256.HashData(HMACSHA256.HashData(master, "kleenestar.mcp.confirmation"u8.ToArray()), content);
        }

        /// <summary>
        /// Writes bytes as URL-safe text.
        /// </summary>
        /// <param name="bytes">The bytes.</param>
        /// <returns>The text.</returns>
        private static string Encode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>
        /// Reads URL-safe text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The bytes.</returns>
        private static byte[] Decode(string text)
        {
            var value = text.Replace('-', '+').Replace('_', '/');

            return Convert.FromBase64String(value.PadRight(value.Length + ((4 - (value.Length % 4)) % 4), '='));
        }

        /// <summary>
        /// The content of a confirmation.
        /// </summary>
        /// <param name="Id">The id its use is recorded under.</param>
        /// <param name="Expires">When it expires.</param>
        /// <param name="Binding">What it is bound to.</param>
        private sealed record Ticket(Guid Id, DateTime Expires, string Binding);
    }
}

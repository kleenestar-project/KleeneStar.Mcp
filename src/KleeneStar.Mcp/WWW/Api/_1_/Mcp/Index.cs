using KleeneStar.Core;
using KleeneStar.Core.WebAttribute;
using KleeneStar.Mcp.WebMcp;
using KleeneStar.Model.Entities;
using System;
using System.Globalization;
using System.Text;
using WebExpress.WebCore.WebAttribute;
using WebExpress.WebCore.WebMessage;
using WebExpress.WebCore.WebRestApi;

namespace KleeneStar.Mcp.WWW.Api._1_.Mcp
{
    /// <summary>
    /// The address AI clients connect to: every message of the Model Context Protocol is a
    /// <c>POST</c> with a personal access token as <c>Authorization: Bearer</c>.
    /// </summary>
    /// <remarks>
    /// The sign-in of a browser does not count, so no web page can act through the session of
    /// its visitor. The scopes of the token are judged per tool (<see cref="TokenScopedAttribute"/>).
    /// </remarks>
    [Title("kleenestar.mcp:mcp.title")]
    [Cache]
    [TokenScoped]
    public sealed class Index : IRestApi
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public Index()
        {
        }

        /// <summary>
        /// Handles <c>POST</c>: a message.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The answer.</returns>
        [Method(RequestMethod.POST)]
        public IResponse Receive(IRequest request)
        {
            var settings = McpHub.Settings;

            if (!settings.Enabled)
            {
                return new ResponseNotFound();
            }

            if (!settings.AllowsOrigin(request?.Header?.Origin))
            {
                return Respond(McpServer.Error(403, null, -32600, "The origin is not allowed."));
            }

            // a credential in a cookie does not count, not even a personal token: a page of another
            // site could make the browser send it
            if (request.Header.GetValue("Authorization")?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) != true
                || CoreHub.AccessTokenManager.GetCurrentToken(request) is not { } token)
            {
                return Respond(McpServer.Error(401, null, -32600, "A personal access token is required."));
            }

            return Answer((request as Request)?.Content ?? [], request.Header.GetValue, request, CoreHub.SessionManager.GetCurrentIdentityId(request), token);
        }

        /// <summary>
        /// Answers a message whose sender is known, unless they send too many or too much.
        /// </summary>
        /// <param name="body">The message.</param>
        /// <param name="header">Returns a header of the request by its name.</param>
        /// <param name="request">The request.</param>
        /// <param name="identityId">The owner of the token.</param>
        /// <param name="token">The token.</param>
        /// <returns>The answer.</returns>
        internal static IResponse Answer(byte[] body, Func<string, string> header, IRequest request, Guid identityId, AccessToken token)
        {
            // first of all, so that a message refused for another reason counts as well
            if (McpServer.Limit(token) is { } refusal)
            {
                return Respond(refusal);
            }

            return body.LongLength > McpHub.Settings.MaxBodyBytes
                ? new ResponsePayloadTooLarge()
                : Respond(McpServer.Handle(body, header, request, identityId, token));
        }

        /// <summary>
        /// Handles <c>GET</c>: the server opens no stream.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns><c>405</c>.</returns>
        [Method(RequestMethod.GET)]
        public IResponse Listen(IRequest request)
        {
            return NotAllowed();
        }

        /// <summary>
        /// Handles <c>DELETE</c>: there is no session to end.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns><c>405</c>.</returns>
        [Method(RequestMethod.DELETE)]
        public IResponse End(IRequest request)
        {
            return NotAllowed();
        }

        /// <summary>
        /// Refuses a method the protocol does not use here.
        /// </summary>
        /// <returns>The response.</returns>
        private static IResponse NotAllowed()
        {
            var response = new ResponseMethodNotAllowed();

            response.Header.AddCustomHeader("Allow", "POST");

            return response;
        }

        /// <summary>
        /// Turns an answer into a response.
        /// </summary>
        /// <param name="answer">The answer.</param>
        /// <returns>The response.</returns>
        private static IResponse Respond(McpAnswer answer)
        {
            Response response = answer.Status switch
            {
                200 => new ResponseOK(),
                202 => new ResponseAccepted(),
                401 => new ResponseUnauthorized(),
                403 => new ResponseForbidden(),
                404 => new ResponseNotFound(),
                429 => new ResponseTooManyRequests(),
                _ => new ResponseBadRequest()
            };

            if (answer.MissingScope is { } scope)
            {
                response.Header.AddCustomHeader("WWW-Authenticate", $"Bearer error=\"insufficient_scope\", scope=\"{scope}\"");
            }

            if (answer.RetryAfter is { } seconds)
            {
                response.Header.AddCustomHeader("Retry-After", seconds.ToString(CultureInfo.InvariantCulture));
            }

            response.Header.CacheControl = "no-store";

            if (answer.Body is null)
            {
                response.Content = Array.Empty<byte>();

                return response;
            }

            response.Content = Encoding.UTF8.GetBytes(answer.Body);

            return response.AddHeaderContentType("application/json");
        }
    }
}

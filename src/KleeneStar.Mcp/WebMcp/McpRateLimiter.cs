using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KleeneStar.Mcp.WebMcp
{
    /// <summary>
    /// Limits how many requests an access token sends within a minute. The minute slides: at no
    /// moment do more than the allowed requests lie within the last sixty seconds.
    /// </summary>
    /// <remarks>
    /// The requests are counted in memory, so every replica counts its own and a restart begins
    /// anew. The limit keeps a runaway client from occupying the installation; it is no quota.
    /// </remarks>
    public sealed class McpRateLimiter
    {
        /// <summary>
        /// The time the requests are counted in.
        /// </summary>
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private readonly Lock _gate = new();
        private readonly Dictionary<Guid, Queue<TimeSpan>> _requests = [];
        private TimeSpan _swept;

        /// <summary>
        /// Counts a request, unless its token has used up the limit. A refused request does not
        /// count, so a client that keeps trying is let in again all the same.
        /// </summary>
        /// <param name="tokenId">The token.</param>
        /// <param name="limit">The most requests within the window; 0 or less for any number.</param>
        /// <param name="now">The time on a clock that never goes back.</param>
        /// <returns>How long to wait, or <see langword="null"/> when the request may proceed.</returns>
        public TimeSpan? Take(Guid tokenId, int limit, TimeSpan now)
        {
            if (limit <= 0)
            {
                return null;
            }

            lock (_gate)
            {
                Sweep(now);

                if (!_requests.TryGetValue(tokenId, out var times))
                {
                    _requests[tokenId] = times = new Queue<TimeSpan>();
                }

                while (times.TryPeek(out var oldest) && now - oldest >= Window)
                {
                    times.Dequeue();
                }

                if (times.Count >= limit)
                {
                    return times.Peek() + Window - now;
                }

                times.Enqueue(now);

                return null;
            }
        }

        /// <summary>
        /// Forgets the tokens that were quiet for a whole window, once per window.
        /// </summary>
        /// <param name="now">The time.</param>
        private void Sweep(TimeSpan now)
        {
            if (now - _swept < Window)
            {
                return;
            }

            _swept = now;

            foreach (var tokenId in _requests.Where(x => x.Value.All(t => now - t >= Window)).Select(x => x.Key).ToList())
            {
                _requests.Remove(tokenId);
            }
        }
    }
}

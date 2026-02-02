using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AdoLite.Core.Base
{
    /// <summary>
    /// Centralized diagnostics hooks for tracing and structured logging.
    /// </summary>
    public static class AdoLiteDiagnostics
    {
        public static readonly ActivitySource ActivitySource = new("AdoLite");

        public static class Events
        {
            public static readonly EventId DbSuccess = new(1000, "AdoLiteDbSuccess");
            public static readonly EventId DbFailure = new(1001, "AdoLiteDbFailure");
        }
    }
}

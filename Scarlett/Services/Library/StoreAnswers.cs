using System;
using System.IO;
using System.Net.Http;

namespace Scarlett.Services.Library
{
    /// <summary>Tells a store that couldn't be reached from one that answered.</summary>
    internal static class StoreAnswers
    {
        /// <summary>
        /// A request failed without an answer (no connection, a timeout, the server's own trouble), so asking again later may
        /// work. Any other failure is an answer Scarlett can't use, which would be the same again.
        /// </summary>
        public static bool None(Exception ex) => ex switch
        {
            HttpRequestException http => http.StatusCode is null || (int)http.StatusCode >= 500,
            OperationCanceledException or IOException => true, // HttpClient's timeout; a connection lost half-way
            _ => false,
        };
    }
}

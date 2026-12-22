using Scarlett.Services.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Xunit;

namespace Scarlett.Tests
{
    public sealed class StoreAnswersTests
    {
        [Fact]
        public void NoConnectionIsNoAnswer()
        {
            Assert.True(StoreAnswers.None(new HttpRequestException("No such host is known.")));
            Assert.True(StoreAnswers.None(new TaskCanceledException("timeout")));
            Assert.True(StoreAnswers.None(new IOException("connection reset")));
            Assert.True(StoreAnswers.None(new HttpRequestException("", null, HttpStatusCode.BadGateway)));
        }

        [Fact]
        public void ARefusalOrAnOddReplyIsOne()
        {
            Assert.False(StoreAnswers.None(new HttpRequestException("", null, HttpStatusCode.NotFound)));
            Assert.False(StoreAnswers.None(new KeyNotFoundException()));
            Assert.False(StoreAnswers.None(new InvalidOperationException()));
        }
    }
}

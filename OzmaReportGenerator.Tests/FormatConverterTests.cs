using ReportGenerator;
using Xunit;

namespace OzmaReportGenerator.Tests
{
    public class FormatConverterTests
    {
        [Theory]
        [InlineData("pdf", "application/pdf")]
        [InlineData("html", "text/html")]
        [InlineData("txt", "text/plain; charset=utf-8")]
        public void GetMediaType_ReturnsContentTypeForEveryConvertedFormat(string format, string expected)
        {
            Assert.Equal(expected, FormatConverter.GetMediaType(format).ToString());
        }
    }
}

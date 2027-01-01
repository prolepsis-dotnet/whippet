using Xunit;

namespace MongoDB.Bson.Tests;

public class DeliberateFailureTests
{
    [Fact]
    public void Fails_on_purpose() => Assert.Equal(1, 2);
}

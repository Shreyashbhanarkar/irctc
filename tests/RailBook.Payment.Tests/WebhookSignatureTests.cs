using RailBook.Payment.Gateway;

namespace RailBook.Payment.Tests;

public sealed class WebhookSignatureTests
{
    private const string Secret = "s3cret";
    private const string Body = """{"event":"payment.captured","amount":100}""";
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    [Fact]
    public void A_fresh_signature_over_the_same_body_is_valid() =>
        Assert.True(WebhookSignature.IsValid(WebhookSignature.Create(Secret, Now, Body), Secret, Body, Now.AddSeconds(30), Tolerance));

    [Theory]
    [InlineData("""{"event":"payment.captured","amount":1000}""", Secret, 0)]
    [InlineData(Body, "other", 0)]
    [InlineData(Body, Secret, 301)]
    [InlineData(Body, Secret, -301)]
    public void Tampered_wrongly_keyed_or_stale_signatures_are_rejected(string body, string secret, int ageSeconds) =>
        Assert.False(WebhookSignature.IsValid(WebhookSignature.Create(Secret, Now, Body), secret, body, Now.AddSeconds(ageSeconds), Tolerance));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1=abc")]
    [InlineData("t=abc,v1=abc")]
    [InlineData("t=1764583200")]
    public void Malformed_headers_are_rejected(string? header) =>
        Assert.False(WebhookSignature.IsValid(header, Secret, Body, Now, Tolerance));

    [Fact]
    public void An_empty_secret_never_validates() =>
        Assert.False(WebhookSignature.IsValid(WebhookSignature.Create("", Now, Body), "", Body, Now, Tolerance));
}

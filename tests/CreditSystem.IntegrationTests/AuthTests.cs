using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CreditSystem.Api.Auth;
using CreditSystem.Api.Me;
using CreditSystem.Domain.Credits;
using CreditSystem.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CreditSystem.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory factory)
{
    [Fact]
    public async Task Registration_grants_500_credits_backed_by_a_single_ledger_entry()
    {
        var user = await factory.RegisterAndLoginAsync();

        var me = await user.Client.GetFromJsonAsync<MeResponse>("/me");

        Assert.Equal(500, me!.Balance);
        var ledger = await factory.QueryDbAsync(db =>
            db.CreditTransactions.Where(t => t.UserId == user.Id).ToListAsync());
        var entry = Assert.Single(ledger);
        Assert.Equal(CreditTransactionType.SignupBonus, entry.Type);
        Assert.Equal(500, entry.Amount);
    }

    [Fact]
    public async Task First_grant_is_scheduled_three_days_after_registration()
    {
        var user = await factory.RegisterAndLoginAsync();

        var me = await user.Client.GetFromJsonAsync<MeResponse>("/me");
        var credits = await user.Client.GetFromJsonAsync<CreditsResponse>("/me/credits");

        Assert.Equal(me!.RegisteredAt.AddDays(3), credits!.NextGrantAt);
        Assert.Equal(0, credits.GrantsApplied);
    }

    [Fact]
    public async Task Registering_an_existing_email_in_different_case_is_rejected()
    {
        var client = factory.CreateClient();
        var email = TestUsers.UniqueEmail();
        await client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, TestUsers.Password));

        var second = await client.PostAsJsonAsync("/auth/register", new RegisterRequest(email.ToUpperInvariant(), TestUsers.Password));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Concurrent_registrations_with_the_same_email_create_exactly_one_user()
    {
        var email = TestUsers.UniqueEmail();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            factory.CreateClient().PostAsJsonAsync("/auth/register", new RegisterRequest(email, TestUsers.Password))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var users = await factory.QueryDbAsync(db => db.Users.CountAsync(u => u.Email == email));
        Assert.Equal(1, users);
    }

    [Theory]
    [InlineData("not-an-email", "long-enough-password")]
    [InlineData("valid@example.test", "short")]
    [InlineData(null, "long-enough-password")]
    public async Task Invalid_registration_input_returns_400(string? email, string password)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/auth/register", new RegisterRequest(email, password));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_401()
    {
        var user = await factory.RegisterAndLoginAsync();
        var client = factory.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Email, "wrong-password"));
        var unknownEmail = await client.PostAsJsonAsync("/auth/login", new LoginRequest(TestUsers.UniqueEmail(), "wrong-password"));

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(), await unknownEmail.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Me_requires_a_token()
    {
        var response = await factory.CreateClient().GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_rejects_a_tampered_token()
    {
        var user = await factory.RegisterAndLoginAsync();
        var token = user.Client.DefaultRequestHeaders.Authorization!.Parameter!;
        var tampered = token[..^4] + (token[^4..] == "AAAA" ? "BBBB" : "AAAA");

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tampered);
        var response = await client.GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

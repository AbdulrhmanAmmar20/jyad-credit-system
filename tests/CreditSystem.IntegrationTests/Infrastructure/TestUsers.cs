using System.Net.Http.Headers;
using System.Net.Http.Json;
using CreditSystem.Api.Auth;
using CreditSystem.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace CreditSystem.IntegrationTests.Infrastructure;

public sealed record TestUser(Guid Id, string Email, HttpClient Client);

public static class TestUsers
{
    public const string Password = "correct-horse-battery";

    // Every test works with fresh users, so tests can share one database without cleanup.
    public static string UniqueEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public static async Task<TestUser> RegisterAndLoginAsync(this ApiFactory factory)
    {
        var email = UniqueEmail();
        var client = factory.CreateClient();

        var register = await client.PostAsJsonAsync("/auth/register", new RegisterRequest(email, Password));
        register.EnsureSuccessStatusCode();
        var registered = (await register.Content.ReadFromJsonAsync<RegisterResponse>())!;

        var login = await client.PostAsJsonAsync("/auth/login", new LoginRequest(email, Password));
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<LoginResponse>())!;

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return new TestUser(registered.Id, email, client);
    }

    public static async Task<T> QueryDbAsync<T>(this ApiFactory factory, Func<CreditDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<CreditDbContext>());
    }
}

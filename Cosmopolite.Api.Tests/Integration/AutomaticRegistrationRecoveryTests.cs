
using System.Net;
using System.Net.Http.Json;
using Cosmopolite.Api.Data;
using Cosmopolite.Api.Models.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cosmopolite.Api.Tests.Integration;

public sealed class AutomaticRegistrationRecoveryTests
    : IClassFixture<AuthSecurityEnvironment>
{
    private readonly AuthSecurityEnvironment _environment;

    public AutomaticRegistrationRecoveryTests(
        AuthSecurityEnvironment environment)
    {
        _environment = environment;
    }

    [Fact]
    public async Task DuplicateUnverifiedEmail_ShouldStartRecovery()
    {
        using var factory = _environment.NewFactory();

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });

        var email = $"automatic-{Guid.NewGuid():N}@example.com";

        // Pierwsza rejestracja.
        using var first = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = "FirstPassword123!",
                displayName = "First User"
            });

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        // Druga rejestracja tego samego adresu.
        using var second = await client.PostAsJsonAsync(
            "/api/auth/register",
            new
            {
                email,
                password = "SecondPassword456!",
                displayName = "Second User"
            });

        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);

        // Odpowiedź nie ujawnia stanu konta.
        Assert.Equal(
            await first.Content.ReadAsStringAsync(),
            await second.Content.ReadAsStringAsync());

        using var scope = factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.False(user.EmailConfirmed);

        // Nie nadpisaliśmy hasła pierwszego użytkownika.
        Assert.True(await userManager.CheckPasswordAsync(
            user, "FirstPassword123!"));

        Assert.False(await userManager.CheckPasswordAsync(
            user, "SecondPassword456!"));

        // Powstał token odzyskiwania.
        Assert.Single(
            await db.RegistrationRecoveryTokens
                .Where(t => t.UserId == user.Id)
                .ToListAsync());
    }
}

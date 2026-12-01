using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using StockGuard.Api.Services.Auth;
using StockGuard.Infrastructure.Data;
using StockGuard.Infrastructure.Data.Entities;
using Xunit;

namespace StockGuard.Tests.Http;

public sealed class LoginLifecycleTests
    : IClassFixture<StockGuardApiFactory>
{
    private readonly StockGuardApiFactory _factory;

    private const string Password =
        "secure login integration test passphrase";

    private const string SessionCookie =
        "__Host-StockGuard.Session";

    private const string SecurityCookie =
        "__Host-StockGuard.Antiforgery";

    public LoginLifecycleTests(
        StockGuardApiFactory factory)
    {
        _factory = factory;
    }

    private static StockGuardDbContext VerifyDatabase(
        IServiceProvider services)
    {
        var context = services
            .GetRequiredService<StockGuardDbContext>();

        Assert.Equal(
            "stockguard_test",
            context.Database.GetDbConnection().Database);

        return context;
    }

    private HttpClient CreateClient()
    {
        return _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
    }

    private async Task WithAccountAsync(
        Func<ApplicationUser, Task> test,
        string state = "active")
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var manager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = $"{Guid.NewGuid():N}@example.test";

        var user = new ApplicationUser
        {
            Email = email,
            UserName = email,
            FirstName = "Login",
            LastName = "Integration",
            EmailConfirmed = state != "unconfirmed",
            IsActive = state != "disabled",
            TwoFactorEnabled = state == "mfa"
        };

        Assert.True(
            (await manager.CreateAsync(user, Password))
            .Succeeded);

        try
        {
            if (state == "locked")
            {
                Assert.True(
                    (await manager.SetLockoutEnabledAsync(
                        user, true)).Succeeded);

                Assert.True(
                    (await manager.SetLockoutEndDateAsync(
                        user,
                        DateTimeOffset.UtcNow.AddMinutes(15)))
                    .Succeeded);
            }

            await test(user);
        }
        finally
        {
            using var cleanup =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                cleanup.ServiceProvider);

            await context.UserSessions
                .Where(x => x.UserId == user.Id)
                .ExecuteDeleteAsync();

            var cleanupManager = cleanup.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var stored = await cleanupManager.FindByIdAsync(
                user.Id.ToString());

            if (stored is not null)
            {
                Assert.True(
                    (await cleanupManager.DeleteAsync(stored))
                    .Succeeded);
            }
        }
    }

    private static IList<SetCookieHeaderValue> GetCookies(
        HttpResponseMessage response)
    {
        return response.Headers.TryGetValues(
            "Set-Cookie", out var values)
            ? SetCookieHeaderValue.ParseList(values.ToArray())
            : new List<SetCookieHeaderValue>();
    }

    private static async Task<(string Cookie, string Token)>
        GetAntiforgeryAsync(
            HttpClient client,
            string? sessionToken = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/auth/antiforgery");

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site", "same-origin");

        if (sessionToken is not null)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie",
                $"{SessionCookie}={sessionToken}");
        }

        using var response =
            await client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        var cookies = GetCookies(response);

        var security = Assert.Single(
            cookies,
            x => x.Name.ToString() == SecurityCookie);

        var token = Assert.Single(
            cookies,
            x => x.Name.ToString() == "XSRF-TOKEN");

        return (
            security.Value.ToString(),
            token.Value.ToString());
    }

    private static async Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        string email,
        string password,
        bool rememberMe = false,
        bool includeCsrf = true,
        string? sessionToken = null)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/login");

        request.Content = JsonContent.Create(new
        {
            email,
            password,
            rememberMe
        });

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site", "same-origin");

        var cookieHeader = string.Empty;

        if (includeCsrf)
        {
            var csrf = await GetAntiforgeryAsync(
                client, sessionToken);

            cookieHeader =
                $"{SecurityCookie}={csrf.Cookie}";

            request.Headers.TryAddWithoutValidation(
                "X-XSRF-TOKEN", csrf.Token);
        }

        if (sessionToken is not null)
        {
            if (cookieHeader.Length > 0)
            {
                cookieHeader += "; ";
            }

            cookieHeader +=
                $"{SessionCookie}={sessionToken}";
        }

        if (cookieHeader.Length > 0)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie", cookieHeader);
        }

        return await client.SendAsync(request);
    }

    private async Task<int> CountSessionsAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();

        var context = VerifyDatabase(
            scope.ServiceProvider);

        return await context.UserSessions
            .CountAsync(x => x.UserId == userId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidLogin_CreatesSecureSession(
        bool rememberMe)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            using var response = await LoginAsync(
                client,
                user.Email!,
                Password,
                rememberMe);

            Assert.Equal(
                HttpStatusCode.NoContent,
                response.StatusCode);

            Assert.Empty(
                await response.Content.ReadAsStringAsync());

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            var cookies = GetCookies(response);

            var cookie = Assert.Single(
                cookies,
                x => x.Name.ToString() == SessionCookie);

            Assert.True(cookie.HttpOnly);
            Assert.True(cookie.Secure);
            Assert.Equal("/", cookie.Path.ToString());
            Assert.False(cookie.Domain.HasValue);
            Assert.Equal(SameSiteMode.Lax, cookie.SameSite);

            Assert.Equal(
                rememberMe,
                cookie.Expires.HasValue);

            var cleared = Assert.Single(
                cookies,
                x => x.Name.ToString() == "XSRF-TOKEN");

            Assert.True(
                string.IsNullOrEmpty(cleared.Value.ToString()));

            var token = cookie.Value.ToString();

            Assert.False(string.IsNullOrWhiteSpace(token));

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var stored = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.UserId == user.Id);

            Assert.Equal(rememberMe, stored.RememberMe);

            Assert.NotEqual(token, stored.TokenHash);

            Assert.Equal(64, stored.TokenHash.Length);

            var validation = scope.ServiceProvider
                .GetRequiredService<SessionValidationService>();

            var result = await validation.ValidateAsync(token);

            Assert.True(result.Succeeded);

            Assert.Equal<Guid?>(user.Id, result.UserId);

            Assert.Equal<Guid?>(stored.Id, result.SessionId);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            Assert.False(
                string.IsNullOrWhiteSpace(csrf.Token));
        });
    }

    [Theory]
    [InlineData("wrong-password")]
    [InlineData("disabled")]
    [InlineData("unconfirmed")]
    [InlineData("locked")]
    [InlineData("mfa")]
    public async Task InvalidLogin_DoesNotCreateSession(
        string state)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var password = state == "wrong-password"
                ? "incorrect login passphrase"
                : Password;

            using var response = await LoginAsync(
                client,
                user.Email!,
                password);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.Equal(
                0, await CountSessionsAsync(user.Id));
        }, state);
    }

    [Fact]
    public async Task MissingCsrf_DoesNotCreateSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            using var response = await LoginAsync(
                client,
                user.Email!,
                Password,
                includeCsrf: false);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.Equal(
                0, await CountSessionsAsync(user.Id));
        });
    }

    [Fact]
    public async Task ExistingSession_RejectsSecondLogin()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            using var first = await LoginAsync(
                client, user.Email!, Password);

            Assert.Equal(
                HttpStatusCode.NoContent,
                first.StatusCode);

            var cookie = Assert.Single(
                GetCookies(first),
                x => x.Name.ToString() == SessionCookie);

            using var second = await LoginAsync(
                client,
                user.Email!,
                Password,
                sessionToken: cookie.Value.ToString());

            Assert.Equal(
                HttpStatusCode.Conflict,
                second.StatusCode);

            Assert.Empty(GetCookies(second));

            Assert.Equal(
                1, await CountSessionsAsync(user.Id));
        });
    }

    [Fact]
    public async Task UnknownAccount_ReturnsGenericFailure()
    {
        using var client = CreateClient();

        using var response = await LoginAsync(
            client,
            $"{Guid.NewGuid():N}@example.test",
            Password);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));

        var body = await response.Content
            .ReadAsStringAsync();

        Assert.Contains(
            "Invalid login credentials.", body);
    }


    private static async Task<string> SignInAsync(
        HttpClient client,
        ApplicationUser user)
    {
        using var response = await LoginAsync(
            client, user.Email!, Password);

        Assert.Equal(
            HttpStatusCode.NoContent,
            response.StatusCode);

        return Assert.Single(
            GetCookies(response),
            x => x.Name.ToString() == SessionCookie)
            .Value.ToString();
    }

    private static async Task<HttpResponseMessage> LogoutAsync(
        HttpClient client,
        string? sessionToken,
        string? securityCookie = null,
        string? csrfToken = null,
        string origin = "same-origin")
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/logout");

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site", origin);

        var cookies = new List<string>();

        if (sessionToken is not null)
        {
            cookies.Add(
                $"{SessionCookie}={sessionToken}");
        }

        if (securityCookie is not null)
        {
            cookies.Add(
                $"{SecurityCookie}={securityCookie}");
        }

        if (cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie",
                string.Join("; ", cookies));
        }

        if (csrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation(
                "X-XSRF-TOKEN", csrfToken);
        }

        return await client.SendAsync(request);
    }

    private async Task<bool> IsSessionValidAsync(
        string token)
    {
        using var scope = _factory.Services.CreateScope();

        VerifyDatabase(scope.ServiceProvider);

        var validation = scope.ServiceProvider
            .GetRequiredService<SessionValidationService>();

        return (await validation.ValidateAsync(token))
            .Succeeded;
    }

    [Fact]
    public async Task Logout_RevokesSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            Assert.True(await IsSessionValidAsync(token));

            using var response = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                response.StatusCode);

            Assert.Empty(
                await response.Content.ReadAsStringAsync());

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            Assert.False(await IsSessionValidAsync(token));

            using var scope =
                _factory.Services.CreateScope();

            var context = VerifyDatabase(
                scope.ServiceProvider);

            var stored = await context.UserSessions
                .AsNoTracking()
                .SingleAsync(x => x.UserId == user.Id);

            Assert.NotNull(stored.RevokedAtUtc);

            Assert.True(
                stored.RevokedAtUtc.Value >=
                stored.CreatedAtUtc);
        });
    }

    [Fact]
    public async Task Logout_ClearsAuthenticationCookies()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                response.StatusCode);

            var cookies = GetCookies(response);

            Assert.Equal(2, cookies.Count);

            var session = Assert.Single(
                cookies,
                x => x.Name.ToString() == SessionCookie);

            var request = Assert.Single(
                cookies,
                x => x.Name.ToString() == "XSRF-TOKEN");

            Assert.True(session.HttpOnly);
            Assert.False(request.HttpOnly);

            Assert.Equal(
                SameSiteMode.Lax, session.SameSite);

            Assert.Equal(
                SameSiteMode.Strict, request.SameSite);

            foreach (var cookie in cookies)
            {
                Assert.True(cookie.Secure);

                Assert.Equal(
                    "/", cookie.Path.ToString());

                Assert.False(cookie.Domain.HasValue);

                Assert.True(string.IsNullOrEmpty(
                    cookie.Value.ToString()));

                Assert.True(
                    (cookie.Expires.HasValue &&
                     cookie.Expires.Value <= DateTimeOffset.UtcNow)
                    ||
                    (cookie.MaxAge.HasValue &&
                     cookie.MaxAge.Value <= TimeSpan.Zero));
            }
        });
    }

    [Fact]
    public async Task Logout_MissingCsrfPreservesSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using var response = await LogoutAsync(
                client, token);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task Logout_InvalidCsrfPreservesSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await LogoutAsync(
                client,
                token,
                csrf.Cookie,
                "invalid-csrf-token");

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    public async Task Logout_UnsafeOriginPreservesSession(
        string origin)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await LogoutAsync(
                client,
                token,
                csrf.Cookie,
                csrf.Token,
                origin);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task Logout_AnonymousRequestIsRejected()
    {
        using var client = CreateClient();

        using var response = await LogoutAsync(
            client, null);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task Logout_InvalidSessionIsRejected()
    {
        using var client = CreateClient();

        using var response = await LogoutAsync(
            client, "invalid-session-token");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task Logout_RevokedTokenCannotBeReused()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var first = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                first.StatusCode);

            using var second = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                second.StatusCode);

            Assert.Empty(GetCookies(second));

            Assert.False(await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task Logout_CustomerCanSignInAgain()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var firstToken = await SignInAsync(
                client, user);

            var csrf = await GetAntiforgeryAsync(
                client, firstToken);

            using var logout = await LogoutAsync(
                client,
                firstToken,
                csrf.Cookie,
                csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                logout.StatusCode);

            var secondToken = await SignInAsync(
                client, user);

            Assert.NotEqual(firstToken, secondToken);

            Assert.False(
                await IsSessionValidAsync(firstToken));

            Assert.True(
                await IsSessionValidAsync(secondToken));

            Assert.Equal(
                2, await CountSessionsAsync(user.Id));
        });
    }

    [Fact]
    public async Task Logout_AnonymousCsrfCannotRevokeSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var anonymousCsrf =
                await GetAntiforgeryAsync(client);

            var token = await SignInAsync(client, user);

            using var response = await LogoutAsync(
                client,
                token,
                anonymousCsrf.Cookie,
                anonymousCsrf.Token);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }



    private static async Task<HttpResponseMessage> RenewAsync(
        HttpClient client,
        string? sessionToken,
        string? securityCookie = null,
        string? csrfToken = null,
        string origin = "same-origin")
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/auth/session/renew");

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site", origin);

        var cookies = new List<string>();

        if (sessionToken is not null)
        {
            cookies.Add(
                $"{SessionCookie}={sessionToken}");
        }

        if (securityCookie is not null)
        {
            cookies.Add(
                $"{SecurityCookie}={securityCookie}");
        }

        if (cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie",
                string.Join("; ", cookies));
        }

        if (csrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation(
                "X-XSRF-TOKEN", csrfToken);
        }

        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Renewal_ValidSessionSucceeds()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await RenewAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            Assert.Empty(GetCookies(response));

            var body = await response.Content
                .ReadAsStringAsync();

            using var document =
                System.Text.Json.JsonDocument.Parse(body);

            var idle = document.RootElement
                .GetProperty("idleExpiresAtUtc")
                .GetDateTime();

            var absolute = document.RootElement
                .GetProperty("absoluteExpiresAtUtc")
                .GetDateTime();

            Assert.True(idle > DateTime.UtcNow);
            Assert.True(absolute >= idle);

            Assert.DoesNotContain(token, body);

            Assert.True(await IsSessionValidAsync(token));

            Assert.Equal(
                1, await CountSessionsAsync(user.Id));
        });
    }

    [Fact]
    public async Task Renewal_AnonymousRequestIsRejected()
    {
        using var client = CreateClient();

        using var response = await RenewAsync(
            client, null);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task Renewal_InvalidSessionIsRejected()
    {
        using var client = CreateClient();

        using var response = await RenewAsync(
            client, "invalid-session-token");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task Renewal_MissingCsrfIsRejected()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using var response = await RenewAsync(
                client, token);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task Renewal_InvalidCsrfIsRejected()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await RenewAsync(
                client,
                token,
                csrf.Cookie,
                "invalid-csrf-token");

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task Renewal_UnsafeOriginIsRejected(
        string origin)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await RenewAsync(
                client,
                token,
                csrf.Cookie,
                csrf.Token,
                origin);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task Renewal_RevokedSessionIsRejected()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var logout = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                logout.StatusCode);

            using var response = await RenewAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.False(await IsSessionValidAsync(token));
        });
    }



    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Renewal_PersistsExpirationExtension(
        bool rememberMe)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            using var login = await LoginAsync(
                client,
                user.Email!,
                Password,
                rememberMe);

            Assert.Equal(
                HttpStatusCode.NoContent,
                login.StatusCode);

            var cookie = Assert.Single(
                GetCookies(login),
                c => c.Name.ToString() == SessionCookie);

            var token = cookie.Value.ToString();

            DateTime originalIdle;
            DateTime originalAbsolute;
            DateTime originalActivity;

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .SingleAsync(s => s.UserId == user.Id);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddMinutes(-20);
                session.LastSeenAtUtc = now.AddMinutes(-10);
                session.IdleExpiresAtUtc = now.AddMinutes(10);

                await db.SaveChangesAsync();

                await db.Entry(session).ReloadAsync();

                originalIdle = session.IdleExpiresAtUtc;
                originalAbsolute = session.AbsoluteExpiresAtUtc;
                originalActivity = session.LastSeenAtUtc;
            }

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await RenewAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .AsNoTracking()
                    .SingleAsync(s => s.UserId == user.Id);

                Assert.True(
                    session.IdleExpiresAtUtc > originalIdle);

                Assert.True(
                    session.LastSeenAtUtc > originalActivity);

                Assert.Equal(
                    originalAbsolute,
                    session.AbsoluteExpiresAtUtc);

                Assert.Equal(
                    rememberMe,
                    session.RememberMe);

                Assert.True(
                    session.IdleExpiresAtUtc <=
                    session.AbsoluteExpiresAtUtc);

                Assert.Null(session.RevokedAtUtc);

                var expectedLifetime = rememberMe
                    ? TimeSpan.FromDays(7)
                    : TimeSpan.FromMinutes(30);

                Assert.InRange(
                    session.IdleExpiresAtUtc -
                    session.LastSeenAtUtc,
                    expectedLifetime - TimeSpan.FromSeconds(1),
                    expectedLifetime + TimeSpan.FromSeconds(1));
            }
        });
    }

    [Fact]
    public async Task Renewal_RespectsAbsoluteExpiration()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            DateTime absolute;

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .SingleAsync(s => s.UserId == user.Id);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddHours(-11);
                session.LastSeenAtUtc = now.AddMinutes(-10);
                session.IdleExpiresAtUtc = now.AddMinutes(2);
                session.AbsoluteExpiresAtUtc = now.AddMinutes(5);

                await db.SaveChangesAsync();

                await db.Entry(session).ReloadAsync();

                absolute = session.AbsoluteExpiresAtUtc;
            }

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var response = await RenewAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            using var verificationScope =
                _factory.Services.CreateScope();

            VerifyDatabase(
                verificationScope.ServiceProvider);

            var verificationDb = verificationScope
                .ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var persisted = await verificationDb.UserSessions
                .AsNoTracking()
                .SingleAsync(s => s.UserId == user.Id);

            Assert.Equal(
                absolute,
                persisted.AbsoluteExpiresAtUtc);

            Assert.Equal(
                absolute,
                persisted.IdleExpiresAtUtc);
        });
    }

    [Fact]
    public async Task Renewal_ExpiredSessionCannotBeRestored()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            DateTime originalIdle;
            DateTime originalActivity;

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .SingleAsync(s => s.UserId == user.Id);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddHours(-2);
                session.LastSeenAtUtc = now.AddHours(-1);
                session.IdleExpiresAtUtc = now.AddMinutes(-10);

                await db.SaveChangesAsync();

                await db.Entry(session).ReloadAsync();

                originalIdle = session.IdleExpiresAtUtc;
                originalActivity = session.LastSeenAtUtc;
            }

            using var response = await RenewAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            using var verificationScope =
                _factory.Services.CreateScope();

            VerifyDatabase(
                verificationScope.ServiceProvider);

            var verificationDb = verificationScope
                .ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var persisted = await verificationDb.UserSessions
                .AsNoTracking()
                .SingleAsync(s => s.UserId == user.Id);

            Assert.Equal(
                originalIdle,
                persisted.IdleExpiresAtUtc);

            Assert.Equal(
                originalActivity,
                persisted.LastSeenAtUtc);

            Assert.False(
                await IsSessionValidAsync(token));
        });
    }



    private static async Task<HttpResponseMessage>
        RequestCurrentUserAsync(
            HttpClient client,
            string? token = null,
            string origin = "same-origin")
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/auth/me");

        request.Headers.TryAddWithoutValidation(
            "Sec-Fetch-Site", origin);

        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation(
                "Cookie",
                $"{SessionCookie}={token}");
        }

        return await client.SendAsync(request);
    }

    [Fact]
    public async Task CurrentUser_ReturnsOnlyProfileAndSessionExpiration()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using var response =
                await RequestCurrentUserAsync(client, token);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            Assert.Empty(GetCookies(response));

            var body =
                await response.Content.ReadAsStringAsync();

            using var document =
                System.Text.Json.JsonDocument.Parse(body);

            var profile = document.RootElement;

            Assert.Equal(
                6,
                profile.EnumerateObject().Count());

            Assert.Equal(
                user.Id,
                profile.GetProperty("userId").GetGuid());

            Assert.Equal(
                user.FirstName,
                profile.GetProperty("firstName").GetString());

            Assert.Equal(
                user.LastName,
                profile.GetProperty("lastName").GetString());

            Assert.Equal(
                user.Email,
                profile.GetProperty("email").GetString());

            var idleExpiration =
                profile.GetProperty("idleExpiresAtUtc")
                    .GetDateTimeOffset();

            var absoluteExpiration =
                profile.GetProperty("absoluteExpiresAtUtc")
                    .GetDateTimeOffset();

            Assert.Equal(TimeSpan.Zero, idleExpiration.Offset);
            Assert.Equal(TimeSpan.Zero, absoluteExpiration.Offset);

            Assert.True(idleExpiration > DateTimeOffset.UtcNow);
            Assert.True(absoluteExpiration >= idleExpiration);

            Assert.DoesNotContain(token, body);
        });
    }

    [Fact]
    public async Task CurrentUser_AnonymousRequestIsRejected()
    {
        using var client = CreateClient();

        using var response =
            await RequestCurrentUserAsync(client);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.True(
            response.Headers.CacheControl?.NoStore == true);

        Assert.Empty(GetCookies(response));
    }

    [Fact]
    public async Task CurrentUser_InvalidSessionIsRejected()
    {
        using var client = CreateClient();

        using var response =
            await RequestCurrentUserAsync(
                client, "invalid-session");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);

        Assert.Empty(GetCookies(response));
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    [InlineData("none")]
    [InlineData("SAME-ORIGIN")]
    public async Task CurrentUser_UnsafeOriginIsRejected(
        string origin)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using var response =
                await RequestCurrentUserAsync(
                    client, token, origin);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                response.StatusCode);

            Assert.Empty(GetCookies(response));

            Assert.True(
                await IsSessionValidAsync(token));
        });
    }

    [Fact]
    public async Task CurrentUser_RevokedSessionIsRejected()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var csrf = await GetAntiforgeryAsync(
                client, token);

            using var logout = await LogoutAsync(
                client, token, csrf.Cookie, csrf.Token);

            Assert.Equal(
                HttpStatusCode.NoContent,
                logout.StatusCode);

            using var response =
                await RequestCurrentUserAsync(client, token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurrentUser_ExpiredSessionIsRejected(
        bool absoluteExpired)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .SingleAsync(s => s.UserId == user.Id);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddHours(-13);
                session.LastSeenAtUtc = now.AddHours(-2);
                session.IdleExpiresAtUtc = now.AddHours(-1);

                if (absoluteExpired)
                {
                    session.AbsoluteExpiresAtUtc =
                        now.AddMinutes(-30);
                }

                await db.SaveChangesAsync();
            }

            using var response =
                await RequestCurrentUserAsync(client, token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));
        });
    }

    [Fact]
    public async Task CurrentUser_DisabledAccountIsRejected()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var account = await db.Users
                    .SingleAsync(u => u.Id == user.Id);

                account.IsActive = false;

                await db.SaveChangesAsync();
            }

            using var response =
                await RequestCurrentUserAsync(client, token);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.Empty(GetCookies(response));
        });
    }

    [Fact]
    public async Task CurrentUser_DoesNotRenewSession()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            DateTime originalActivity;
            DateTime originalIdle;
            DateTime originalAbsolute;

            using (var scope = _factory.Services.CreateScope())
            {
                VerifyDatabase(scope.ServiceProvider);

                var db = scope.ServiceProvider
                    .GetRequiredService<StockGuardDbContext>();

                var session = await db.UserSessions
                    .SingleAsync(s => s.UserId == user.Id);

                var now = DateTime.UtcNow;

                session.CreatedAtUtc = now.AddMinutes(-20);
                session.LastSeenAtUtc = now.AddMinutes(-10);
                session.IdleExpiresAtUtc = now.AddMinutes(10);

                await db.SaveChangesAsync();

                await db.Entry(session).ReloadAsync();

                originalActivity = session.LastSeenAtUtc;
                originalIdle = session.IdleExpiresAtUtc;
                originalAbsolute = session.AbsoluteExpiresAtUtc;
            }

            for (var index = 0; index < 3; index++)
            {
                using var response =
                    await RequestCurrentUserAsync(client, token);

                Assert.Equal(
                    HttpStatusCode.OK,
                    response.StatusCode);

                Assert.Empty(GetCookies(response));
            }

            using var verificationScope =
                _factory.Services.CreateScope();

            VerifyDatabase(
                verificationScope.ServiceProvider);

            var verificationDb = verificationScope
                .ServiceProvider
                .GetRequiredService<StockGuardDbContext>();

            var persisted = await verificationDb.UserSessions
                .AsNoTracking()
                .SingleAsync(s => s.UserId == user.Id);

            Assert.Equal(
                originalActivity,
                persisted.LastSeenAtUtc);

            Assert.Equal(
                originalIdle,
                persisted.IdleExpiresAtUtc);

            Assert.Equal(
                originalAbsolute,
                persisted.AbsoluteExpiresAtUtc);
        });
    }



    [Theory]
    [InlineData("identical")]
    [InlineData("invalid-first")]
    [InlineData("invalid-last")]
    [InlineData("case-variant")]
    [InlineData("separate-headers")]
    public async Task CurrentUser_DuplicateCookiesAreRejected(
        string scenario)
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            var validCookie = $"{SessionCookie}={token}";
            var invalidCookie = $"{SessionCookie}=invalid";

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "/api/auth/me");

            request.Headers.TryAddWithoutValidation(
                "Sec-Fetch-Site",
                "same-origin");

            switch (scenario)
            {
                case "identical":
                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        $"{validCookie}; {validCookie}");
                    break;

                case "invalid-first":
                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        $"{invalidCookie}; {validCookie}");
                    break;

                case "invalid-last":
                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        $"{validCookie}; {invalidCookie}");
                    break;

                case "case-variant":
                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        $"{validCookie}; {SessionCookie.ToLowerInvariant()}={token}");
                    break;

                case "separate-headers":
                    request.Headers.TryAddWithoutValidation(
                        "Cookie",
                        new[] { validCookie, invalidCookie });
                    break;

                default:
                    throw new InvalidOperationException(
                        "Unknown test scenario.");
            }

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.Unauthorized,
                response.StatusCode);

            Assert.True(
                response.Headers.CacheControl?.NoStore == true);

            Assert.Empty(GetCookies(response));

            Assert.True(
                await IsSessionValidAsync(token));

            using var validResponse =
                await RequestCurrentUserAsync(client, token);

            Assert.Equal(
                HttpStatusCode.OK,
                validResponse.StatusCode);
        });
    }

    [Fact]
    public async Task CurrentUser_UnrelatedCookiesAreAllowed()
    {
        await WithAccountAsync(async user =>
        {
            using var client = CreateClient();

            var token = await SignInAsync(client, user);

            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                "/api/auth/me");

            request.Headers.TryAddWithoutValidation(
                "Sec-Fetch-Site",
                "same-origin");

            request.Headers.TryAddWithoutValidation(
                "Cookie",
                $"theme=dark; {SessionCookie}={token}; language=en");

            using var response =
                await client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);

            Assert.Empty(GetCookies(response));
        });
    }

}

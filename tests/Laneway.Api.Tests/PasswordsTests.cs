using Microsoft.AspNetCore.Identity;
using Xunit;

namespace Laneway.Api.Tests;

public class PasswordsTests
{
    private const string Plain = "violet harbor kettle";
    private const string Ligature = "ﬁve plum tractors";

    private readonly CountingHasher _hasher = new();
    private readonly Passwords _passwords;
    private readonly User _user;

    public PasswordsTests()
    {
        _passwords = new Passwords(_hasher);
        _user = UserWith(_passwords.Hash("quiet harbor lantern"));
    }

    [Theory]
    [InlineData(Plain, 1)]
    [InlineData(Ligature, 2)]
    public void A_wrong_password_runs_a_second_check_only_when_its_nfkc_form_differs(string password, int checks)
    {
        Assert.False(_passwords.Verify(_user, password).Matched);
        Assert.Equal(checks, _hasher.Checks);
    }

    [Fact]
    public void A_matching_plain_password_runs_one_check()
    {
        var user = UserWith(_passwords.Hash(Plain));

        Assert.True(_passwords.Verify(user, Plain).Matched);
        Assert.Equal(1, _hasher.Checks);
    }

    [Theory]
    [InlineData(Plain, 1)]
    [InlineData(Ligature, 2)]
    public void The_dummy_check_runs_as_many_checks_as_a_wrong_password(string password, int checks)
    {
        _passwords.VerifyDummy(password);

        Assert.Equal(checks, _hasher.Checks);
    }

    private static User UserWith(string passwordHash) => new()
    {
        Username = "ana-waweru",
        Email = "ana@example.com",
        PasswordHash = passwordHash,
        FirstName = "Ana",
        LastName = "Waweru",
        Language = "en-US",
        TimeZone = "UTC",
        Location = "Nairobi"
    };

    private sealed class CountingHasher : IPasswordHasher<User>
    {
        private readonly PasswordHasher<User> _inner = new();

        public int Checks { get; private set; }

        public string HashPassword(User user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            Checks++;
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}

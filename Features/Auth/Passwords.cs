using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Laneway.Api;

public sealed class Passwords
{
    public const int Iterations = 220_000;

    public const int MinimumLength = 8;

    public const int MaximumLength = 128;

    private readonly IPasswordHasher<User> _hasher;

    private readonly string _dummyHash;

    public Passwords()
        : this(new PasswordHasher<User>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = Iterations
        })))
    {
    }

    internal Passwords(IPasswordHasher<User> hasher)
    {
        _hasher = hasher;
        _dummyHash = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
    }

    [return: NotNullIfNotNull(nameof(password))]
    public static string? Normalize(string? password) => password?.Normalize(NormalizationForm.FormC);

    public static int Length(string password) => password.EnumerateRunes().Count();

    public string Hash(string password) => _hasher.HashPassword(null!, password);

    public PasswordCheck Verify(User user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);

        return VerifyEitherForm(user, user.PasswordHash, password) switch
        {
            (PasswordVerificationResult.Failed, _) => new PasswordCheck(false, user.PasswordHash),
            (PasswordVerificationResult.SuccessRehashNeeded, _) or (_, MatchedForm.Nfkc) =>
                new PasswordCheck(true, Hash(password)),
            _ => new PasswordCheck(true, user.PasswordHash)
        };
    }

    public bool Matches(string passwordHash, string password) =>
        VerifyEitherForm(null!, passwordHash, password).Result != PasswordVerificationResult.Failed;

    public void VerifyDummy(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        _hasher.VerifyHashedPassword(null!, _dummyHash, password);
        if (Nfkc(password) is { } compatible)
        {
            _hasher.VerifyHashedPassword(null!, _dummyHash, compatible);
        }
    }

    private (PasswordVerificationResult Result, MatchedForm Form) VerifyEitherForm(
        User user, string passwordHash, string password)
    {
        var result = _hasher.VerifyHashedPassword(user, passwordHash, password);
        if (result != PasswordVerificationResult.Failed || Nfkc(password) is not { } compatible)
        {
            return (result, MatchedForm.Nfc);
        }

        return (_hasher.VerifyHashedPassword(user, passwordHash, compatible), MatchedForm.Nfkc);
    }

    private static string? Nfkc(string password)
    {
        var compatible = password.Normalize(NormalizationForm.FormKC);
        return compatible == password ? null : compatible;
    }

    private enum MatchedForm
    {
        Nfc,
        Nfkc
    }
}

public readonly record struct PasswordCheck(bool Matched, string HashToStore);

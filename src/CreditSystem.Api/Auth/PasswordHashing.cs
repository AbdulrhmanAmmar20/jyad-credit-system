using Microsoft.AspNetCore.Identity;

namespace CreditSystem.Api.Auth;

// Uses Identity's PasswordHasher (salted PBKDF2) without pulling in the rest of Identity.
public sealed class PasswordHashing
{
    private static readonly object HashContext = new();
    private readonly PasswordHasher<object> _hasher = new();
    private readonly string _dummyHash;

    public PasswordHashing() => _dummyHash = Hash(Guid.NewGuid().ToString());

    public string Hash(string password) => _hasher.HashPassword(HashContext, password);

    public bool Verify(string hash, string password) =>
        _hasher.VerifyHashedPassword(HashContext, hash, password) is not PasswordVerificationResult.Failed;

    // Called for unknown emails so they take as long to reject as a wrong password,
    // which stops response timing from revealing which emails are registered.
    public void VerifyAgainstDummy(string password) => Verify(_dummyHash, password);
}

namespace YoloSafe.Core.Abstractions;

/// <summary>Protects sensitive configuration values before persistence.</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}

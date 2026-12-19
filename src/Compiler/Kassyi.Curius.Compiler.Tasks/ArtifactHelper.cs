using Kassyi.Curius.Cryptography;

namespace Kassyi.Curius.Compiler.Tasks;

public static class ArtifactHelper
{
    /// <summary>
    /// Diagnostic warning code emitted when an artifact is signed using the default development signing key.
    /// </summary>
    public const string DefaultSigningKeyWarningCode = "CURI5002";

    /// <summary>
    /// Diagnostic error code emitted when CURIUS_SIGNING_KEY is set but is invalid.
    /// </summary>
    public const string InvalidSigningKeyErrorCode = "CURI5003";

    /// <summary>
    /// The variable that held the signing key under the project's former name. A build that still sets
    /// only this one stops with error CURI5003 instead of signing with the development key without notice.
    /// </summary>
    private const string FormerSigningKeyVariable = "GSHARP_SIGNING_KEY"; // curius-rename: keep

    /// <summary>
    /// Signs the file at <paramref name="outputFilePath"/> in place: appends the Ed25519 signature made with the key in
    /// <c>CURIUS_SIGNING_KEY</c>, or with the development key (after warning CURI5002) when neither that variable nor
    /// the former one is set.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the file was signed; <see langword="false"/> after error CURI5003 when
    /// <c>CURIUS_SIGNING_KEY</c> holds no valid key, or when only the former variable is set, with the file left
    /// unchanged.
    /// </returns>
    /// <exception cref="IOException">The file cannot be read or written.</exception>
    public static bool TrySignArtifact(string outputFilePath, TaskLoggingHelper log)
    {
        if (!TryResolveSigningKey(log, out var keySeed))
        {
            return false;
        }

        var fileData = File.ReadAllBytes(outputFilePath);
        var signature = Ed25519.Sign(fileData, keySeed);

        var signedData = new byte[fileData.Length + Ed25519.SignatureSize];
        Buffer.BlockCopy(fileData, 0, signedData, 0, fileData.Length);
        Buffer.BlockCopy(signature, 0, signedData, fileData.Length, Ed25519.SignatureSize);
        File.WriteAllBytes(outputFilePath, signedData);
        return true;
    }

    /// <summary>
    /// Returns the public key that <see cref="TrySignArtifact"/> signs with (the key in
    /// <c>CURIUS_SIGNING_KEY</c>, or the development key) as lowercase hex, or <c>invalid</c> when the variable
    /// holds no valid key or only the former variable is set. A build records it, so that changing the key signs the
    /// artifacts again.
    /// </summary>
    public static string GetSigningKeyFingerprint()
    {
        var envKey = Environment.GetEnvironmentVariable("CURIUS_SIGNING_KEY");
        byte[] publicKey;
        if (string.IsNullOrWhiteSpace(envKey) && IsFormerSigningKeySet())
        {
            return "invalid";
        }

        if (string.IsNullOrWhiteSpace(envKey))
        {
            publicKey = Ed25519.DefaultDevPublicKey.ToArray();
        }
        else if (TryParseSigningKey(envKey.AsSpan().Trim(), out var keySeed, out _))
        {
            publicKey = Ed25519.GetPublicKey(keySeed);
        }
        else
        {
            return "invalid";
        }

        const string HexDigits = "0123456789abcdef";
        var hex = new char[publicKey.Length * 2];
        for (var i = 0; i < publicKey.Length; i++)
        {
            hex[i * 2] = HexDigits[publicKey[i] >> 4];
            hex[i * 2 + 1] = HexDigits[publicKey[i] & 0xF];
        }

        return new string(hex);
    }

    private static bool TryResolveSigningKey(TaskLoggingHelper log, out byte[] keySeed)
    {
        var envKey = Environment.GetEnvironmentVariable("CURIUS_SIGNING_KEY");
        if (string.IsNullOrWhiteSpace(envKey) && IsFormerSigningKeySet())
        {
            log.LogError(
                subcategory: null,
                errorCode: InvalidSigningKeyErrorCode,
                helpKeyword: null,
                file: null,
                lineNumber: 0,
                columnNumber: 0,
                endLineNumber: 0,
                endColumnNumber: 0,
                message: $"{FormerSigningKeyVariable} is set, but Curius reads the signing key from " +
                    "CURIUS_SIGNING_KEY. Rename the variable to CURIUS_SIGNING_KEY; the artifact was not signed.");
            keySeed = [];
            return false;
        }

        if (string.IsNullOrWhiteSpace(envKey))
        {
            log.LogWarning(
                subcategory: null,
                warningCode: DefaultSigningKeyWarningCode,
                helpKeyword: null,
                file: null,
                lineNumber: 0,
                columnNumber: 0,
                endLineNumber: 0,
                endColumnNumber: 0,
                message: "FATBIN artifact signed using the default Curius development key. Do NOT use this binary in production environments; specify 'CURIUS_SIGNING_KEY' to sign with a private key.");
            keySeed = Ed25519.DefaultDevKeySeed.ToArray();
            return true;
        }

        var trimmed = envKey.AsSpan().Trim();
        if (TryParseSigningKey(trimmed, out keySeed, out var reason))
        {
            return true;
        }

        log.LogError(
            subcategory: null,
            errorCode: InvalidSigningKeyErrorCode,
            helpKeyword: null,
            file: null,
            lineNumber: 0,
            columnNumber: 0,
            endLineNumber: 0,
            endColumnNumber: 0,
            message: $"CURIUS_SIGNING_KEY is set but is not a valid signing key: {reason}. Expected 64 hex characters or 44 Base64 characters ending with '='.");
        keySeed = [];
        return false;
    }

    private static bool IsFormerSigningKeySet() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FormerSigningKeyVariable));

    private static bool TryParseSigningKey(ReadOnlySpan<char> trimmed, out byte[] bytes, out string reason)
    {
        bytes = [];
        reason = string.Empty;

        if (trimmed.Length == 64)
        {
            if (TryParseHex(trimmed, out bytes))
            {
                return true;
            }

            reason = "invalid character";
            return false;
        }

        if (trimmed.Length == 44)
        {
            if (trimmed[43] == '=')
            {
                if (IsValidBase64Head(trimmed.Slice(0, 43)))
                {
                    bytes = Convert.FromBase64String(trimmed.ToString());
                    return true;
                }

                reason = "invalid character";
                return false;
            }

            reason = "expected 44 Base64 characters ending with '='";
            return false;
        }

        if (ContainsInvalidChar(trimmed))
        {
            reason = "invalid character";
            return false;
        }

        if (trimmed[trimmed.Length - 1] == '=' || HasChar(trimmed, '+') || HasChar(trimmed, '/'))
        {
            reason = "expected 44 Base64 characters ending with '='";
            return false;
        }

        reason = "expected 64 hex characters";
        return false;
    }

    private static bool IsValidBase64Head(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (!(c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '/'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsInvalidChar(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (!(c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '+' or '/' or '='))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasChar(ReadOnlySpan<char> span, char target)
    {
        for (var i = 0; i < span.Length; i++)
        {
            if (span[i] == target)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseHex(ReadOnlySpan<char> hex, out byte[] bytes)
    {
        bytes = new byte[32];
        for (var i = 0; i < 32; i++)
        {
            var hi = HexVal(hex[i * 2]);
            var lo = HexVal(hex[i * 2 + 1]);
            if (hi < 0 || lo < 0)
            {
                bytes = [];
                return false;
            }

            bytes[i] = (byte)((hi << 4) | lo);
        }

        return true;
    }

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    public static string GetCleanKernelFileName(string sourcePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(sourcePath);
        if (fileName.EndsWith(".g", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName.AsSpan(0, fileName.Length - 2).ToString();
        }

        return fileName;
    }

    /// <summary>
    /// Maps a native C++ unit source path (<c>{stem}.g.cpp</c> or <c>{stem}.{i}.g.cpp</c>) to its module stem and
    /// unit stem so all translation units of one module link into a single <c>{ModuleStem}_{arch}.dll</c>.
    /// </summary>
    public static (string ModuleStem, string UnitStem) GetNativeModuleAndUnitStem(string sourcePath)
    {
        var unitStem = GetCleanKernelFileName(sourcePath);
        var lastDot = unitStem.LastIndexOf('.');
        if (lastDot > 0 && IsAsciiNonNegativeInt(unitStem.AsSpan(lastDot + 1)))
        {
            return (unitStem.AsSpan(0, lastDot).ToString(), unitStem);
        }

        return (unitStem, unitStem);
    }

    private static bool IsAsciiNonNegativeInt(ReadOnlySpan<char> span)
    {
        if (span.Length == 0)
        {
            return false;
        }

        long value = 0;
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c is < '0' or > '9')
            {
                return false;
            }

            value = value * 10 + (c - '0');
            if (value > int.MaxValue)
            {
                return false;
            }
        }

        return true;
    }
}

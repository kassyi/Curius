namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>The outcome of <see cref="FermatAlgorithm.VerifyProof"/>.</summary>
public readonly record struct FermatPrpVerificationResult
{
    /// <summary>
    /// Gets whether the Pietrzak proof passed every domain guard and final squaring check, and, when it reports a
    /// composite <c>N</c>, the order rule: the claimed <c>a^(N-1)</c> must not have an order that divides <c>L</c>, the
    /// part of <c>(N - 1) / 2</c> made of primes up to <c>2^28</c>. A prover who claims a residue off by an element of
    /// such a small order can pass the halving checks of a prime <c>N</c> in about as many tries as the order, so a
    /// proof that could be one of those is reported as invalid and the test is to be repeated with another base.
    /// A probable-prime verdict also needs the product of the final claims to be invertible modulo <c>N</c> (a value of
    /// the proof that shares a factor with <c>N</c> makes every final check hold modulo that factor), and the verifier
    /// computes <c>a^(N-1) mod N</c> itself (<see cref="System.Numerics.BigInteger.ModPow"/> for <c>E &lt;= 31</c>, a
    /// full <see cref="FermatAlgorithm.Run"/> for <c>E &gt;= 32</c>); a proof that fails either is invalid.
    /// </summary>
    public bool IsValid { get; init; }

    /// <summary>
    /// Gets whether <see cref="IsValid"/> is <see langword="true"/> and <c>u_K * a^10 == u_E (mod N)</c>, that is
    /// <c>a^(N-1) = 1 (mod N)</c>; always
    /// <see langword="false"/> when <see cref="IsValid"/> is <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// A <see langword="true"/> value rests on the verifier's own computation of <c>a^(N-1) mod N</c>, not on the
    /// proof: for a composite <c>N</c>, a prover who picks a base whose <c>a^(N-1)</c> has a small order can shift
    /// <c>u_K</c> by that element and pass every halving check with a few tries per round, and no known check cheaper
    /// than the chain detects that. For <c>E &gt;= 32</c> this costs one full test per reported probable prime.
    /// A composite verdict rests on the proof alone.
    /// </remarks>
    public bool IsProbablePrime { get; init; }

    /// <summary>
    /// Gets the low 64 bits of <c>|u_K * a^10 mod N|</c> (the signed form <c>min(x, N - x)</c>, as the proof states its
    /// residues) when <see cref="IsValid"/> is <see langword="true"/>; otherwise 0.
    /// </summary>
    public ulong Residue64 { get; init; }

    /// <summary>
    /// Gets the low 64 bits of <c>|u_E mod N|</c> (the signed form) when <see cref="IsValid"/> is
    /// <see langword="true"/>; otherwise 0.
    /// </summary>
    public ulong CheckResidue64 { get; init; }

    /// <summary>
    /// Gets the modular squarings performed during verification, including the chain of the run that confirms a
    /// probable-prime verdict for <c>E &gt;= 32</c> but not the squarings of that run's Gerbicz-Li checks.
    /// </summary>
    public long Squarings { get; init; }

    /// <summary>Gets the wall-clock verification time.</summary>
    public TimeSpan Elapsed { get; init; }

    /// <summary>Gets <see langword="null"/> when <see cref="IsValid"/> is <see langword="true"/>; otherwise a diagnostic reason.</summary>
    public string? FailureReason { get; init; }

    internal static FermatPrpVerificationResult Valid(
        PietrzakEndpointVerdict verdict,
        long squarings,
        TimeSpan elapsed) =>
        new()
        {
            IsValid = true,
            IsProbablePrime = verdict.IsProbablePrime,
            Residue64 = verdict.Residue64,
            CheckResidue64 = verdict.CheckResidue64,
            Squarings = squarings,
            Elapsed = elapsed,
            FailureReason = null,
        };

    internal static FermatPrpVerificationResult Invalid(long squarings, TimeSpan elapsed, string reason) =>
        new()
        {
            IsValid = false,
            IsProbablePrime = false,
            Squarings = squarings,
            Elapsed = elapsed,
            FailureReason = reason,
        };
}


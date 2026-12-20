namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>
/// Verifies dual-segment batched <see cref="FermatPrpProof"/> instances in the signed form <c>|x|</c>
/// (<see cref="SignedResidueForm"/>): a residue above <c>(N - 1) / 2</c> is rejected, and every claim is reduced to
/// <c>|x|</c> before it is hashed or compared.
/// </summary>
internal static class PietrzakProofVerifier
{
    /// <summary>Verifies <paramref name="proof"/> with the order rule at <see cref="HalfOrderSmoothPart.PrimeBound"/>.</summary>
    public static FermatPrpVerificationResult Verify(FermatPrpProof proof) =>
        Verify(proof, HalfOrderSmoothPart.PrimeBound);

    /// <summary>
    /// Verifies <paramref name="proof"/> with the order rule at <paramref name="primeBound"/>. Only tests pass another
    /// bound than <see cref="HalfOrderSmoothPart.PrimeBound"/>, so that an exponent whose half order has a prime factor
    /// above a small bound can be forged and refused without the trial division of the full bound.
    /// </summary>
    public static FermatPrpVerificationResult Verify(FermatPrpProof proof, int primeBound) =>
        Verify(proof, primeBound, HalfGcdOptions.Default);

    /// <summary>
    /// Verifies <paramref name="proof"/> as <see cref="Verify(FermatPrpProof, int)"/> with the gcd of the unit check
    /// changing method at <paramref name="gcdOptions"/>. Only tests pass other sizes than
    /// <see cref="HalfGcdOptions.Default"/>, so that the subquadratic gcd runs on small proofs.
    /// </summary>
    internal static FermatPrpVerificationResult Verify(FermatPrpProof proof, int primeBound, HalfGcdOptions gcdOptions)
    {
        ArgumentNullException.ThrowIfNull(proof);
        var stopwatch = Stopwatch.StartNew();
        var result = VerifyHalvings(proof, primeBound, gcdOptions, stopwatch);
        if (!result.IsProbablePrime)
        {
            return result;
        }

        // The halving checks have released their modulus, so the recomputing run does not hold two sets of GPU buffers.
        var isProbablePrime = IsFermatProbablePrime(proof.Header, out var recomputeSquarings);
        var squarings = result.Squarings + recomputeSquarings;
        if (!isProbablePrime)
        {
            return FermatPrpVerificationResult.Invalid(
                squarings,
                stopwatch.Elapsed,
                "The proof claims a^(N-1) = 1 (mod N), but a^(N-1) mod N computed directly is not 1: " +
                "N is composite and the probable-prime verdict is forged.");
        }

        return result with { Squarings = squarings, Elapsed = stopwatch.Elapsed };
    }

    /// <summary>
    /// Runs every check of <see cref="Verify(FermatPrpProof, int, HalfGcdOptions)"/> that reads the proof: the domain
    /// guards, the halving rounds, the final checks, the unit check of a probable-prime verdict and the order rule of a
    /// composite one. The GPU modulus it creates is released before it returns.
    /// </summary>
    private static FermatPrpVerificationResult VerifyHalvings(
        FermatPrpProof proof,
        int primeBound,
        HalfGcdOptions gcdOptions,
        Stopwatch stopwatch)
    {
        var header = proof.Header;

        if (ValidateMetadata(proof) is { } metadataError)
        {
            return FermatPrpVerificationResult.Invalid(0, stopwatch.Elapsed, metadataError);
        }

        using var modulus = FermatModulusHelper.CreateModulus(header.E, GpuKernelLoader.IsCpuFallbackMode);
        var math = new PietrzakArithmetic(modulus);
        if (ValidateResidues(proof, modulus, math) is { } residueError)
        {
            return FermatPrpVerificationResult.Invalid(0, stopwatch.Elapsed, residueError);
        }

        var schedule = new PietrzakSchedule(header);
        var uE = proof.ResidueE.Span;
        var uK = proof.ResidueK.Span;

        var startWords = FermatModulusHelper.StartWords(header.E, header.Base, header.ResidueWords);
        var a0 = math.SquareFrom(startWords, schedule.Remainder);
        var b0 = math.SquareFrom(uE, 1 + schedule.Remainder);

        // Round 0 folds the two segment claims (a_0 -> u_E and b_0 -> u_K); every later round folds the rho copies.
        uint[][] xs = [math.Abs(a0), math.Abs(b0)];
        uint[][] ys = [uE.ToArray(), uK.ToArray()];
        var witnessIndex = 0;
        for (var round = 0; round < schedule.ProofPower; round++)
        {
            var m = xs.Length;
            var witnesses = new uint[m][];
            for (var j = 0; j < m; j++)
            {
                witnesses[j] = proof.Witnesses[witnessIndex++].ToArray();
            }

            var challenges = new ulong[PietrzakSchedule.Repetitions * m];
            schedule.DeriveRoundChallenges(round, xs, ys, witnesses, challenges);
            var nextXs = new uint[PietrzakSchedule.Repetitions][];
            var nextYs = new uint[PietrzakSchedule.Repetitions][];
            math.FoldClaims(xs, ys, witnesses, challenges, nextXs, nextYs);
            xs = nextXs;
            ys = nextYs;
        }

        // Each copy is checked on its own. Checking a random combination of them would bring the chance of an error of
        // order q back to 1 / q, which is what the copies are there to remove.
        for (var copy = 0; copy < xs.Length; copy++)
        {
            var finalX = math.Abs(math.SquareFrom(xs[copy], schedule.StepSize));
            if (IsZero(finalX) || IsZero(ys[copy]) || !finalX.AsSpan().SequenceEqual(ys[copy]))
            {
                return FermatPrpVerificationResult.Invalid(
                    math.Squarings,
                    stopwatch.Elapsed,
                    $"Final Pietrzak check X^(2^d) == Y (mod N) failed for copy {copy}.");
            }
        }

        var verdict = math.ComputeEndpointVerdict(proof);
        if (verdict.IsProbablePrime &&
            ProbablePrimeError(math.MultiplyAll(ys), modulus.GetModulus(), gcdOptions) is { } probablePrimeError)
        {
            return FermatPrpVerificationResult.Invalid(math.Squarings, stopwatch.Elapsed, probablePrimeError);
        }

        if (!verdict.IsProbablePrime && IsOrderRuleViolated(proof, verdict, primeBound, ref math, out var smoothPart))
        {
            return FermatPrpVerificationResult.Invalid(
                math.Squarings,
                stopwatch.Elapsed,
                $"The claimed residue a^(N-1) has an order that divides {smoothPart}, the part of (N - 1) / 2 made of " +
                $"primes up to {primeBound}. Such a proof cannot be told from a forged one; run the test again with another base.");
        }

        return FermatPrpVerificationResult.Valid(verdict, math.Squarings, stopwatch.Elapsed);
    }

    /// <summary>
    /// Returns why a probable-prime verdict that passed the halving checks cannot be trusted, or
    /// <see langword="null"/>: the unit check. The product of the final claims <c>Y_0 * Y_1 * Y_2</c> must be
    /// invertible modulo <c>N</c>. A value that shares a prime <c>p</c> with <c>N</c> stays <c>0 (mod p)</c> under
    /// every product and power, so the final checks hold modulo <c>p</c> as <c>0 == 0</c> and a prover can claim any
    /// <c>u_K</c> there. The product of the three final claims has every value of the proof as a factor: each round
    /// multiplies all its witnesses into every copy, and round 0 takes <c>u_E</c> into copies 0 and 2 and <c>u_K</c>
    /// into copy 1, so one gcd covers the whole proof. Such a value proves <c>N</c> composite. The check never refuses
    /// an honest proof: its values are powers of <c>a</c>, a unit. The gcd is <see cref="HalfGcd"/>, subquadratic; a
    /// divisor it reports is checked to divide both values before the verdict is refused.
    /// </summary>
    private static string? ProbablePrimeError(uint[] claimProduct, BigInteger n, HalfGcdOptions gcdOptions)
    {
        var product = new BigInteger(MemoryMarshal.AsBytes(claimProduct.AsSpan()), isUnsigned: true);
        var divisor = HalfGcd.GreatestCommonDivisor(product, n, gcdOptions);
        if (!divisor.IsOne)
        {
            // A refusal must rest on a real common factor, never on a defect of the gcd
            if (!HalfGcd.Divides(divisor, n, gcdOptions) || !HalfGcd.Divides(divisor, product, gcdOptions))
            {
                throw new InvalidOperationException(
                    "The gcd of the unit check returned a value that does not divide both operands: " +
                    "an internal error.");
            }

            // The divisor is N itself when the product is 0 modulo N (Y_0 = N / 3 and Y_1 = 3 for an even E, where 3
            // divides N), so it is described by its size and its low bits: a decimal string of an N-sized value takes
            // time quadratic in its length.
            return $"The final Pietrzak claims share a divisor of {divisor.GetBitLength()} bits " +
                $"(low 64 bits 0x{(ulong)(divisor & ulong.MaxValue):X16}) with N, so a value of the proof is not " +
                "invertible modulo N: N is composite and the probable-prime verdict is forged.";
        }

        return null;
    }

    /// <summary>
    /// Returns whether <c>a^(N-1) = 1 (mod N)</c>, computed without the proof (the direct check). A prover can shift
    /// <c>u_K</c> by a unit <c>W</c> of small order (<c>W = a^(N-1)</c> when <c>N</c> is composite) and absorb <c>W</c>
    /// in the witnesses, trying a few choices per round until the challenges let every copy pass; no known check
    /// cheaper than the chain removes that. Below <c>2^64</c> this is <see cref="BigInteger.ModPow"/>, in fewer
    /// multiplications than the halving checks take; for <c>E &gt;= 32</c> a full <see cref="FermatAlgorithm"/> run
    /// with the proof's base, whose Gerbicz-Li check guards the chain. Probable primes are rare, so this costs one test
    /// per reported probable prime, as the double checks of GIMPS and PrimeGrid do. <paramref name="squarings"/>
    /// receives the squarings of that run's chain (<see cref="FermatPrpResult.Iterations"/>), without the squarings of
    /// its Gerbicz-Li checks. The run throws <see cref="InvalidOperationException"/> when its check fails
    /// <see cref="FermatPrpOptions.MaxConsecutiveRollbacks"/> times in a row.
    /// </summary>
    internal static bool IsFermatProbablePrime(FermatPrpProofHeader header, out long squarings)
    {
        if (header.E <= QuadraticHostModulus.MaxExponent)
        {
            var n = (BigInteger.One << (2 * header.E + 1)) - (BigInteger.One << header.E) +
                QuadraticFoldModulus.ConstantTerm;
            squarings = 0;
            return BigInteger.ModPow(header.Base, n - 1, n).IsOne;
        }

        using var recompute = new FermatAlgorithm(header.E, header.Base);
        var result = recompute.Run();
        squarings = result.Iterations;
        return result.IsProbablePrime;
    }

    /// <summary>
    /// Returns whether a composite verdict rests on a claimed <c>a^(N-1)</c> of small order. A prover who claims
    /// <c>u_K * h</c> for an element <c>h</c> of odd order <c>q</c> gets its halving checks through with probability
    /// <c>1 / q</c> per try, so the claim <c>|u_K * a^10| != u_E</c> alone proves nothing. Raising both sides to
    /// <see cref="HalfOrderSmoothPart"/> removes every <c>h</c> whose order has only prime factors up to the bound:
    /// when <c>N</c> is prime the two powers are equal, so equal powers mean the verdict cannot be trusted.
    /// </summary>
    private static bool IsOrderRuleViolated(
        FermatPrpProof proof,
        in PietrzakEndpointVerdict verdict,
        int primeBound,
        ref PietrzakArithmetic math,
        out BigInteger smoothPart)
    {
        smoothPart = HalfOrderSmoothPart.Of(proof.E, primeBound);
        if (smoothPart.IsOne)
        {
            return false;
        }

        var verdictPower = math.PowAbs(verdict.Residue, smoothPart);
        var endpointPower = math.PowAbs(proof.ResidueE.Span, smoothPart);
        return verdictPower.AsSpan().SequenceEqual(endpointPower);
    }

    private static string? ValidateMetadata(FermatPrpProof proof)
    {
        var header = proof.Header;
        if (header.E < QuadraticFoldModulus.MinExponent || header.E > FermatAlgorithm.MaxExponent)
        {
            return $"Exponent E = {header.E} is outside [{QuadraticFoldModulus.MinExponent}, {FermatAlgorithm.MaxExponent}].";
        }

        if (header.Base < 2)
        {
            return $"Base {header.Base} must be at least 2.";
        }

        if (header.ProofPower < 1 || header.ProofPower > FermatPrpProof.MaxProofPower || (1L << header.ProofPower) > header.E)
        {
            return $"ProofPower {header.ProofPower} must be in [1, {FermatPrpProof.MaxProofPower}] with 2^ProofPower <= E ({header.E}).";
        }

        var expectedWords = QuadraticFoldModulus.WordsOf(header.E);
        if (header.ResidueWords != expectedWords)
        {
            return $"ResidueWords {header.ResidueWords} does not match expected {expectedWords}.";
        }

        var expectedWitnesses = new PietrzakSchedule(header).WitnessCount;
        if (proof.Witnesses.Count != expectedWitnesses)
        {
            return $"Expected {expectedWitnesses} witnesses for ProofPower {header.ProofPower}, got {proof.Witnesses.Count}.";
        }

        if (header.E <= QuadraticHostModulus.MaxExponent && FermatModulusHelper.IsTrivialBase(header.E, header.Base, out _, out _))
        {
            return $"Base {header.Base} is trivial modulo N({header.E}).";
        }

        if (FermatModulusHelper.SmallDivisor(header.E, header.Base) is { } divisor)
        {
            return $"Base {header.Base} shares divisor {divisor} with N({header.E}).";
        }

        return null;
    }

    private static string? ValidateResidues(FermatPrpProof proof, ISquaringModulus modulus, in PietrzakArithmetic math)
    {
        var words = proof.ResidueWords;
        if (!IsNonZeroSignedResidue(proof.ResidueE.Span, words, modulus, math))
        {
            return "ResidueE must be a non-zero residue in the signed form, at most (N - 1) / 2.";
        }

        if (!IsNonZeroSignedResidue(proof.ResidueK.Span, words, modulus, math))
        {
            return "ResidueK must be a non-zero residue in the signed form, at most (N - 1) / 2.";
        }

        for (var t = 0; t < proof.Witnesses.Count; t++)
        {
            if (!IsNonZeroSignedResidue(proof.Witnesses[t].Span, words, modulus, math))
            {
                return $"Witness mu_{t} must be a non-zero residue in the signed form, at most (N - 1) / 2.";
            }
        }

        return null;
    }

    private static bool IsNonZeroSignedResidue(
        ReadOnlySpan<uint> words,
        int expectedWords,
        ISquaringModulus modulus,
        in PietrzakArithmetic math) =>
        words.Length == expectedWords && !IsZero(words) && modulus.IsBelowModulus(words) && math.IsSigned(words);

    private static bool IsZero(ReadOnlySpan<uint> words)
    {
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}

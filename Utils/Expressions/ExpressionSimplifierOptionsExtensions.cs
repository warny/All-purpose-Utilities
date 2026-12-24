using System;

namespace Utils.Expressions;

/// <summary>
/// The chained writing of <see cref="ExpressionSimplifierOptions"/>: one method per property, with its name, so that
/// <c>new ExpressionSimplifierOptions().PolynomialFactoring().NaNFoldingMode(ExpressionNaNFoldingMode.Mathematical)</c> gives the value of
/// <c>new ExpressionSimplifierOptions { PolynomialFactoring = true, NaNFoldingMode = ExpressionNaNFoldingMode.Mathematical }</c>.
/// </summary>
/// <remarks>
/// The options are immutable: each method returns a copy and leaves its receiver unchanged, so the result must be kept. They are
/// extension methods because a type cannot declare a property and a method of the same name.
/// </remarks>
public static class ExpressionSimplifierOptionsExtensions
{
    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.TrustPolicy"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value">The trust given to the declarations.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="ExpressionTrustPolicy"/>.</exception>
    public static ExpressionSimplifierOptions TrustPolicy(this ExpressionSimplifierOptions options, ExpressionTrustPolicy value)
        => NotNull(options) with { TrustPolicy = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.AggressiveSimplification"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value"><see langword="true"/> to relax the guarantees on identity and timing.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ExpressionSimplifierOptions AggressiveSimplification(this ExpressionSimplifierOptions options, bool value = true)
        => NotNull(options) with { AggressiveSimplification = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.ExceptionPreservation"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value">The exception categories to preserve.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value has a flag outside <see cref="ExpressionExceptionPreservation.All"/>.</exception>
    public static ExpressionSimplifierOptions ExceptionPreservation(this ExpressionSimplifierOptions options, ExpressionExceptionPreservation value)
        => NotNull(options) with { ExceptionPreservation = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.NaNFoldingMode"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value">The mode of the <c>NaN</c> fold.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a defined <see cref="ExpressionNaNFoldingMode"/>.</exception>
    public static ExpressionSimplifierOptions NaNFoldingMode(this ExpressionSimplifierOptions options, ExpressionNaNFoldingMode value)
        => NotNull(options) with { NaNFoldingMode = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.PolynomialFactoring"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value"><see langword="true"/> to factor the polynomials.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ExpressionSimplifierOptions PolynomialFactoring(this ExpressionSimplifierOptions options, bool value = true)
        => NotNull(options) with { PolynomialFactoring = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.CommonDivisorFactoring"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value"><see langword="true"/> to factor the common divisor of the linear sums.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ExpressionSimplifierOptions CommonDivisorFactoring(this ExpressionSimplifierOptions options, bool value = true)
        => NotNull(options) with { CommonDivisorFactoring = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.SimplifyQuotedExpressions"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value"><see langword="true"/> to simplify the quoted expressions.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ExpressionSimplifierOptions SimplifyQuotedExpressions(this ExpressionSimplifierOptions options, bool value = true)
        => NotNull(options) with { SimplifyQuotedExpressions = value };

    /// <summary>Returns a copy of <paramref name="options"/> with another <see cref="ExpressionSimplifierOptions.ResourceLimits"/>.</summary>
    /// <param name="options">The options to copy.</param>
    /// <param name="value">The limits, or <see langword="null"/> for those of the constructor of the simplifier.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static ExpressionSimplifierOptions ResourceLimits(this ExpressionSimplifierOptions options, ExpressionResourceLimits? value)
        => NotNull(options) with { ResourceLimits = value };

    /// <summary>Checks the receiver of a chained method.</summary>
    /// <param name="options">The receiver.</param>
    /// <returns><paramref name="options"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    private static ExpressionSimplifierOptions NotNull(ExpressionSimplifierOptions options)
        => options ?? throw new ArgumentNullException(nameof(options));
}

using System.Linq.Expressions;

namespace Utils.Expressions;

/// <summary>
/// The probe that records the prepared copy of one raw binary node (mission FLATTEN-MULT, <c>docs/expressions/SimplifierFlatten.md</c>
/// §36.3): a rule that transforms a node it built can then recognize, in <see cref="ExpressionTransformer.FinalizeExpression"/>, the
/// object its own transformation finalizes, by identity, without any other context.
/// </summary>
public abstract partial class ExpressionTransformer
{
    /// <summary>The probe watching a raw binary node on the current thread, or <see langword="null"/>.</summary>
    [System.ThreadStatic]
    private static PreparedBinaryProbe? t_preparedBinaryProbe;

    /// <summary>
    /// Watches <paramref name="raw"/> on the current thread: the next <c>PrepareBinary</c> of that very object records the node it
    /// builds in the returned probe. The caller restores the previous probe with <see cref="RestorePreparedBinaryProbe"/> in a
    /// <see langword="finally"/>.
    /// </summary>
    /// <param name="raw">The raw node, built by the caller and given to no one else.</param>
    /// <param name="previous">Receives the probe that was active, to restore.</param>
    /// <returns>The new probe.</returns>
    internal static PreparedBinaryProbe WatchPreparedBinary(BinaryExpression raw, out PreparedBinaryProbe? previous)
    {
        previous = t_preparedBinaryProbe;
        var probe = new PreparedBinaryProbe(raw);
        t_preparedBinaryProbe = probe;
        return probe;
    }

    /// <summary>Restores the probe <see cref="WatchPreparedBinary"/> replaced.</summary>
    /// <param name="previous">The probe that was active before.</param>
    internal static void RestorePreparedBinaryProbe(PreparedBinaryProbe? previous) => t_preparedBinaryProbe = previous;

    /// <summary>
    /// The raw node a probe watches and the prepared node recorded for it. This type only holds data. The raw node is a fresh
    /// object of the caller, so only the treatment of that node records it: a nested treatment prepares other objects.
    /// </summary>
    internal sealed class PreparedBinaryProbe
    {
        /// <summary>Creates a probe of <paramref name="raw"/>.</summary>
        /// <param name="raw">The watched raw node.</param>
        public PreparedBinaryProbe(BinaryExpression raw) => Raw = raw;

        /// <summary>Gets the watched raw node.</summary>
        public BinaryExpression Raw { get; }

        /// <summary>Gets or sets the prepared node built for <see cref="Raw"/>, once prepared.</summary>
        public BinaryExpression? Prepared { get; set; }
    }
}

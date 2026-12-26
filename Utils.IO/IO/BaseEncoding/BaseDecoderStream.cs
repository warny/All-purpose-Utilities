using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using Utils.Objects;

namespace Utils.IO.BaseEncoding;

/// <summary>
/// Writes base-encoded characters and produces binary output to an underlying <see cref="Stream"/>.
/// By default the decoder operates in strict mode: characters outside the alphabet, misplaced
/// padding and incomplete symbol groups are rejected. Pass <c>strict</c> = false
/// to revert to the original permissive behaviour.
/// <para>
/// <b>Streaming, non-transactional output:</b> <see cref="BaseDecoderStream"/> is a classical
/// streaming decoder, not a transactional validator. Every complete decoded byte is written to
/// <see cref="Stream"/> as soon as enough input has been processed to produce it — well before
/// <see cref="Close"/> is called. Some validation can only be performed once the full input has
/// been seen, in particular the terminal checks performed by <see cref="Close"/> (incomplete final
/// quantum, non-zero trailing bits, incorrect padding count). A <see cref="FormatException"/>
/// raised by a later input character or by <see cref="Close"/> therefore does <b>not</b> roll back
/// bytes already written to <see cref="Stream"/>; those bytes remain exactly as emitted. Callers
/// that require atomic, all-or-nothing publication must supply an explicit staging stream of their
/// own choosing (for example <see cref="StreamValidator"/> or a temporary <see cref="MemoryStream"/>)
/// and commit it only after <see cref="Close"/> has returned successfully.
/// </para>
/// </summary>
public class BaseDecoderStream : TextWriter
{
    /// <summary>Gets the target binary stream.</summary>
    public Stream Stream { get; }

    /// <summary>Gets the descriptor that defines the base encoding alphabet.</summary>
    protected IBaseDescriptor BaseDescriptor { get; }

    private readonly char[] toIgnore;
    private readonly bool strict;

    /// <inheritdoc />
    /// <remarks>The input is made of characters that are never encoded, so this is <see cref="Encoding.Unicode"/>, as for <see cref="StringWriter"/>.</remarks>
    public override Encoding Encoding => Encoding.Unicode;

    private int currentValue;
    private int dataLength;
    private int sourceLength;
    private int actualTargetLength;

    // Strict-mode state: count filler characters seen so the count can be validated at Close()
    private int fillerCount;
    private bool _closed;

    /// <summary>
    /// Initializes a new instance of the <see cref="BaseDecoderStream"/> class.
    /// </summary>
    /// <param name="stream">The target binary stream.</param>
    /// <param name="baseDescriptor">Descriptor defining the base alphabet.</param>
    /// <param name="strict">
    /// When <see langword="true"/> (default), malformed input throws <see cref="FormatException"/>.
    /// When <see langword="false"/>, filler characters are silently ignored everywhere (legacy behaviour).
    /// </param>
    public BaseDecoderStream(Stream stream, IBaseDescriptor baseDescriptor, bool strict = true)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        BaseDescriptor = baseDescriptor ?? throw new ArgumentNullException(nameof(baseDescriptor));
        this.strict = strict;

        toIgnore = BaseDescriptor.Filler is not null
            ? BaseDescriptor.Separator.Union(new[] { ' ', BaseDescriptor.Filler.Value }).ToArray()
            : BaseDescriptor.Separator.Union(new[] { ' ' }).ToArray();
    }

    /// <summary>
    /// Writes a single base character to the decoder. Whenever enough characters have accumulated to
    /// complete a byte, that byte is written to <see cref="Stream"/> immediately, before this call
    /// returns. If a later call throws <see cref="FormatException"/>, bytes already emitted by earlier
    /// calls are not undone. No recovery or continuation guarantee is made for the decoder's internal
    /// parsing state after such an exception; callers should treat the decoding operation as aborted.
    /// </summary>
    /// <param name="value">The encoded character.</param>
    /// <exception cref="ObjectDisposedException">Thrown when writing after the decoder is closed.</exception>
    /// <exception cref="FormatException">
    /// Thrown in strict mode when <paramref name="value"/> is not a valid alphabet character,
    /// or padding appears in an illegal position.
    /// </exception>
    public override void Write(char value)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        // Separator / whitespace: always ignored
        if (BaseDescriptor.Separator.Contains(value) || value == ' ')
            return;

        // Filler (padding) character
        if (BaseDescriptor.Filler.HasValue && value == BaseDescriptor.Filler.Value)
        {
            if (strict)
            {
                if (BaseDescriptor.FillerMod == 0)
                    throw new FormatException("This encoding does not use padding characters.");
                if (dataLength == 0 && sourceLength == 0)
                    throw new FormatException("Padding character at start of input.");
                fillerCount++;
            }
            // Permissive mode: ignore filler everywhere (legacy behaviour)
            return;
        }

        if (strict && fillerCount > 0)
            throw new FormatException("Data character encountered after padding.");

        sourceLength++;
        int charValue;
        try
        {
            charValue = BaseDescriptor[value];
        }
        catch (Exception)
        {
            if (strict)
                throw new FormatException($"Character '{value}' is not part of the encoding alphabet.");
            return;
        }

        currentValue = (currentValue << BaseDescriptor.BitsWidth) | charValue;
        dataLength += BaseDescriptor.BitsWidth;

        if (dataLength >= 8)
        {
            actualTargetLength++;
            dataLength -= 8;
            Stream.WriteByte((byte)((currentValue >> dataLength) & 0xFF));
        }
    }

    /// <summary>
    /// Performs terminal validation (final quantum completeness, trailing-bit and padding-count
    /// checks) and flushes <see cref="Stream"/>. This is <b>not</b> a commit operation: every complete
    /// byte decoded from previously written characters has already been written to <see cref="Stream"/>
    /// by <see cref="Write(char)"/>. A <see cref="FormatException"/> thrown here reports that the input
    /// was malformed overall, but does not undo those already-written bytes.
    /// After the first call (successful or not) the instance is permanently condemned:
    /// any subsequent <see cref="Write(char)"/> call throws <see cref="ObjectDisposedException"/>.
    /// A second call to <see cref="Close"/> is always a no-op.
    /// TextWriter resources are released even when a <see cref="FormatException"/> is thrown.
    /// </summary>
    /// <exception cref="FormatException">
    /// Thrown in strict mode when the input length is incomplete, trailing bits are non-zero,
    /// or the padding count does not match the expected value.
    /// </exception>
    public override void Close()
    {
        if (_closed)
            return;
        // Condemn immediately so that any Write() after Close() — regardless of whether
        // the validation below succeeds — throws ObjectDisposedException.
        _closed = true;

        // Capture the validation exception so that cleanup exceptions from Flush/Close
        // cannot mask the original format error.
        ExceptionDispatchInfo? validationError = null;
        try
        {
            if (dataLength > 0)
            {
                // dataLength holds the leftover bits after all whole bytes were emitted, i.e.
                // (sourceLength * BitsWidth) mod 8. A valid terminal quantum leaves fewer than one
                // symbol worth of bits (dataLength < BitsWidth): those bits are discarded padding.
                // When dataLength >= BitsWidth an extra, unusable symbol was supplied — for example a
                // single Base16 or Base64 symbol — which can never complete a byte and is a format error.
                int bitsWidth = BaseDescriptor.BitsWidth;
                if (strict)
                {
                    if (dataLength >= bitsWidth)
                        throw new FormatException($"Incomplete final quantum: {dataLength} leftover bit(s) do not form a valid terminal group.");

                    // The leftover bits are padding and must all be zero.
                    int mask = (1 << dataLength) - 1;
                    if ((currentValue & mask) != 0)
                        throw new FormatException("Non-zero trailing bits in final quantum.");
                }
            }

            // Strict: validate the exact number of padding characters
            if (strict && BaseDescriptor.Filler.HasValue && BaseDescriptor.FillerMod > 0)
            {
                int expectedFillerCount = (BaseDescriptor.FillerMod - (sourceLength % BaseDescriptor.FillerMod)) % BaseDescriptor.FillerMod;
                if (fillerCount != expectedFillerCount)
                    throw new FormatException($"Expected {expectedFillerCount} padding character(s) but received {fillerCount}.");
            }
        }
        catch (Exception ex)
        {
            validationError = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            try
            {
                Flush();
                base.Close();
            }
            catch when (validationError is not null)
            {
                // A cleanup exception must not replace the original validation error.
            }
        }

        // Re-throw outside the finally so the original stack trace is preserved.
        validationError?.Throw();
    }

    /// <inheritdoc />
    public override void Flush()
    {
        Stream.Flush();
    }
}

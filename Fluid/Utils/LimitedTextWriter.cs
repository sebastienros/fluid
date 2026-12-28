using System.Text;

namespace Fluid.Utils
{
    /// <summary>
    /// Limits the number of characters that can be written to another <see cref="TextWriter"/>, which it doesn't dispose.
    /// </summary>
    internal sealed class LimitedTextWriter : TextWriter
    {
        private readonly TextWriter _inner;
        private readonly int _maximum;
        private int _written;

        public LimitedTextWriter(TextWriter inner, int maximum) : base(inner.FormatProvider)
        {
            _inner = inner;
            _maximum = maximum;
            // Not CoreNewLine: WriteLine(string) uses a copy of it that only this property updates.
            NewLine = inner.NewLine;
        }

        public override Encoding Encoding => _inner.Encoding;

        public override void Write(char value)
        {
            Count(1);
            _inner.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Count(count);
            _inner.Write(buffer, index, count);
        }

        public override void Write(string value)
        {
            Count(value?.Length ?? 0);
            _inner.Write(value);
        }

        public override Task WriteAsync(char value)
        {
            Count(1);
            return _inner.WriteAsync(value);
        }

        public override Task WriteAsync(char[] buffer, int index, int count)
        {
            Count(count);
            return _inner.WriteAsync(buffer, index, count);
        }

        public override Task WriteAsync(string value)
        {
            Count(value?.Length ?? 0);
            return _inner.WriteAsync(value);
        }

#if NET6_0_OR_GREATER
        public override void Write(ReadOnlySpan<char> buffer)
        {
            Count(buffer.Length);
            _inner.Write(buffer);
        }

        public override Task WriteAsync(ReadOnlyMemory<char> buffer, CancellationToken cancellationToken = default)
        {
            Count(buffer.Length);
            return _inner.WriteAsync(buffer, cancellationToken);
        }
#endif

        public override void Flush() => _inner.Flush();

        public override Task FlushAsync() => _inner.FlushAsync();

        private void Count(int length)
        {
            if (length > _maximum - _written)
            {
                ExceptionHelper.ThrowMaximumOutputSizeException(_maximum);
            }

            _written += length;
        }
    }
}

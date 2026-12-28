using Fluid.Values;

namespace Fluid.Utils
{
    /// <summary>
    /// Records which parts of a string built by a filter are not to be encoded, when it combines text that is
    /// (e.g., from the arguments) and text that isn't (e.g., an input returned by <c>escape</c> or <c>capture</c>).
    /// </summary>
    /// <remarks>
    /// The parts are added in the order of the text. Anything that isn't known to be raw is encoded.
    /// </remarks>
    internal struct RawRangesBuilder
    {
        // Pairs of start (inclusive) and end (exclusive) indexes, in order. Contiguous ranges are merged.
        private int[] _ranges;
        private int _count;
        private int _position;

        /// <summary>
        /// Adds text that is encoded.
        /// </summary>
        public void AddEncoded(int length)
        {
            _position += length;
        }

        /// <summary>
        /// Adds text that is not encoded.
        /// </summary>
        public void AddRaw(int length)
        {
            AddRawAt(_position, length);
            _position += length;
        }

        /// <summary>
        /// Adds a part of the text of a value, which is encoded like this value is.
        /// </summary>
        public void Add(FluidValue source, int start, int length)
        {
            var raw = (source as StringValue)?.RawRanges;

            if (raw is null)
            {
                AddEncoded(length);
                return;
            }

            if (raw.Length == 0)
            {
                AddRaw(length);
                return;
            }

            // Find the first range that ends after the start.
            var low = 0;
            var high = raw.Length / 2;
            while (low < high)
            {
                var middle = (low + high) >>> 1;
                if (raw[middle * 2 + 1] <= start)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            var end = start + length;
            for (var i = low * 2; i < raw.Length && raw[i] < end; i += 2)
            {
                var rangeStart = Math.Max(raw[i], start);
                var rangeEnd = Math.Min(raw[i + 1], end);
                AddRawAt(_position + rangeStart - start, rangeEnd - rangeStart);
            }

            _position += length;
        }

        /// <summary>
        /// Adds text that a filter wrote instead of a part of the text of a value. It's raw when all of this part is.
        /// </summary>
        public void AddReplacement(FluidValue source, int start, int length, int replacementLength)
        {
            var part = new RawRangesBuilder();
            part.Add(source, start, length);

            if (part._count == 2 && part._ranges[1] - part._ranges[0] == length)
            {
                AddRaw(replacementLength);
            }
            else
            {
                AddEncoded(replacementLength);
            }
        }

        private void AddRawAt(int start, int length)
        {
            if (length <= 0)
            {
                return;
            }

            if (_count > 0 && _ranges[_count - 1] == start)
            {
                _ranges[_count - 1] += length;
                return;
            }

            if (_ranges is null)
            {
                // A single range is by far the most common result, and the array is then used as is.
                _ranges = new int[2];
            }
            else if (_count == _ranges.Length)
            {
                Array.Resize(ref _ranges, _count * 2);
            }

            _ranges[_count++] = start;
            _ranges[_count++] = start + length;
        }

        /// <summary>
        /// Creates the value for the text whose parts were added.
        /// </summary>
        public StringValue ToValue(string text)
        {
            // Encode everything if the parts don't match the text, rather than writing the wrong ones as they are.
            if (_count == 0 || _position != text.Length)
            {
                return new StringValue(text);
            }

            if (_count == 2 && _ranges[0] == 0 && _ranges[1] == text.Length)
            {
                return new StringValue(text, encode: false);
            }

            if (_count < _ranges.Length)
            {
                Array.Resize(ref _ranges, _count);
            }

            return StringValue.CreateWithRawRanges(text, _ranges);
        }
    }
}

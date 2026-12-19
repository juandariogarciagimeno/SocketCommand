using SevenZip;

namespace SocketCommand.Compression._7Zip
{
    /// <summary>Exposes low-level LZMA compression and decompression operations.</summary>
    public static class SevenZipCompressor
    {
        /// <summary>Compresses data using LZMA.</summary>
        /// <param name="data">Input bytes.</param>
        /// <returns>Compressed bytes.</returns>
        public static byte[] CompressLZMA(byte[] data)
        {
            if (data.Length == 0)
                throw new ArgumentException("Data is empty.");

            using MemoryStream inputStream = new MemoryStream(data);
            using MemoryStream outputStream = new MemoryStream();

            SevenZip.Compression.LZMA.Encoder encoder = new SevenZip.Compression.LZMA.Encoder();

            var props = GetEncoderProperties();
            encoder.SetCoderProperties(props.Item1, props.Item2);

            encoder.WriteCoderProperties(outputStream);

            // Write the decompressed file size.
            outputStream.Write(BitConverter.GetBytes(inputStream.Length), 0, 8);

            // Encode the file.
            encoder.Code(inputStream, outputStream, inputStream.Length, -1, null);

            return outputStream.ToArray();
        }
        /// <summary>Decompresses LZMA data without an explicit output-size limit.</summary>
        /// <param name="data">Compressed bytes.</param>
        /// <returns>Decompressed bytes.</returns>
        public static byte[] DecompressLZMA(byte[] data)
        {
            try
            {
                return DecompressLZMA(data, int.MaxValue);
            }
            catch (InvalidDataException ex)
            {
                throw new ArgumentException("Data has invalid format. Probably wasn't compressed", ex);
            }
        }

        /// <summary>Decompresses LZMA data while enforcing a maximum output size.</summary>
        /// <param name="data">Compressed bytes.</param>
        /// <param name="maxOutputSize">Maximum number of decompressed bytes.</param>
        /// <returns>Decompressed bytes.</returns>
        public static byte[] DecompressLZMA(byte[] data, int maxOutputSize)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(data);
                if (maxOutputSize <= 0)
                    throw new ArgumentOutOfRangeException(nameof(maxOutputSize), "Maximum output size must be greater than zero.");

                if (data.Length < 13)
                    throw new ArgumentException("Data is too short to be a valid LZMA compressed stream.");

                using MemoryStream inputStream = new MemoryStream(data);
                using BoundedMemoryStream outputStream = new BoundedMemoryStream(maxOutputSize);

                SevenZip.Compression.LZMA.Decoder decoder = new SevenZip.Compression.LZMA.Decoder();

                byte[] properties = new byte[5];
                inputStream.Read(properties, 0, 5);

                byte[] fileLengthBytes = new byte[8];
                inputStream.Read(fileLengthBytes, 0, 8);
                long fileLength = BitConverter.ToInt64(fileLengthBytes, 0);
                if (fileLength < 0 || fileLength > maxOutputSize)
                    throw new InvalidDataException($"Decompressed data exceeds the maximum allowed size of {maxOutputSize} bytes.");

                decoder.SetDecoderProperties(properties);
                decoder.Code(inputStream, outputStream, inputStream.Length, fileLength, null);

                return outputStream.ToArray();
            }
            catch (DataErrorException)
            {
                throw new ArgumentException("Data has invalid format. Probably wasn't compressed");
            }
        }

        private sealed class BoundedMemoryStream : MemoryStream
        {
            private readonly int maxLength;

            public BoundedMemoryStream(int maxLength) => this.maxLength = maxLength;

            public override void Write(byte[] buffer, int offset, int count)
            {
                EnsureWithinLimit(count);
                base.Write(buffer, offset, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                EnsureWithinLimit(buffer.Length);
                base.Write(buffer);
            }

            public override void WriteByte(byte value)
            {
                EnsureWithinLimit(1);
                base.WriteByte(value);
            }

            private void EnsureWithinLimit(int count)
            {
                if (count < 0 || this.Position > this.maxLength - count)
                    throw new InvalidDataException($"Decompressed data exceeds the maximum allowed size of {this.maxLength} bytes.");
            }
        }

        private static (CoderPropID[], object[] prop) GetEncoderProperties()
        {
            bool eos = false;
            int dictionary = 1 << 21;
            int posStateBits = 2;
            int litContextBits = 3; // for normal files
                                    // UInt32 litContextBits = 0; // for 32-bit data
            int litPosBits = 0;
            // UInt32 litPosBits = 2; // for 32-bit data
            int algorithm = 2;
            int numFastBytes = 128;
            string mf = "bt4";

           CoderPropID[] propIDs = new CoderPropID[]
           {
               CoderPropID.DictionarySize,
               CoderPropID.PosStateBits,
               CoderPropID.LitContextBits,
               CoderPropID.LitPosBits,
               CoderPropID.Algorithm,
               CoderPropID.NumFastBytes,
               CoderPropID.MatchFinder,
               CoderPropID.EndMarker
           };
           object[] properties = new object[]
           {
               dictionary,
               posStateBits,
               litContextBits,
               litPosBits,
               algorithm,
               numFastBytes,
               mf,
               eos
            };

            return (propIDs, properties);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Patternr.Core.Tokens;

namespace Patternr.Core.Index
{
    /// <summary>
    /// Builds <c>sa.bin</c> from <c>tokens.bin</c> with bounded memory, resuming an interrupted build.
    /// </summary>
    /// <remarks>
    /// Suffixes are bucketed by their first two tokens, which in bucket order is already their sorted
    /// order by those two. Buckets are gathered in batches of about <c>batchSize</c> positions, one
    /// pass over the tokens per batch; each bucket is sorted with multikey quicksort from token 2 to
    /// the depth, and the batch is appended to <c>sa.bin.partial</c>, which becomes <c>sa.bin</c> at
    /// the end. Suffixes equal to the depth stay in any order, which keeps repetitive maps cheap.
    /// </remarks>
    public static class SuffixArrayBuilder
    {
        public const int DefaultDepth = 64;

        // First token: a note, 0..OffGrid. Second: any token, 0..End.
        private const int SecondTokens = Tokenizer.End + 1;
        private const int BucketCount = (Tokenizer.OffGrid + 1) * SecondTokens;

        /// <param name="depth">Tokens compared when sorting; longer patterns check the rest one hit at a time.</param>
        /// <param name="batchSize">Positions gathered at once: 4 bytes each, plus as much to write them.</param>
        /// <param name="progress">The share of suffixes sorted, 0 to 1, after each batch.</param>
        public static unsafe void Build(
            string directory,
            int depth = DefaultDepth,
            int batchSize = 1 << 23,
            IProgress<double>? progress = null,
            CancellationToken cancellation = default)
        {
            if (depth < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(depth), "The two bucket tokens are always sorted.");
            }
            using var tokens = new MappedFile(Path.Combine(directory, IndexFiles.Tokens));
            var t = tokens.Pointer;
            var length = tokens.Length;

            var bucketStarts = new long[BucketCount + 1];
            for (long p = 0; p < length; p++)
            {
                if (t[p] <= Tokenizer.OffGrid)
                {
                    // A note is never last: every text ends in END.
                    bucketStarts[t[p] * SecondTokens + t[p + 1] + 1]++;
                }
            }
            for (var b = 0; b < BucketCount; b++)
            {
                bucketStarts[b + 1] += bucketStarts[b];
            }
            var total = bucketStarts[BucketCount];

            var partialPath = Path.Combine(directory, IndexFiles.SuffixArrayPartial);
            using (var output = OpenPartial(partialPath, depth, bucketStarts, out var bucket))
            {
                var sorter = new BucketSorter(t, depth);
                var positions = Array.Empty<uint>();
                var bytes = new byte[1 << 20];
                progress?.Report(total == 0 ? 1 : (double)bucketStarts[bucket] / total);
                while (bucket < BucketCount)
                {
                    cancellation.ThrowIfCancellationRequested();

                    // Buckets [first, bucket) form the batch; a bucket bigger than a batch gets one to itself.
                    var first = bucket;
                    var batchStart = bucketStarts[first];
                    do
                    {
                        bucket++;
                    }
                    while (bucket < BucketCount && bucketStarts[bucket + 1] - batchStart <= batchSize);
                    var count = (int)(bucketStarts[bucket] - batchStart);
                    if (count == 0)
                    {
                        continue;
                    }
                    if (positions.Length < count)
                    {
                        positions = new uint[Math.Max(count, Math.Min(batchSize, total))];
                    }

                    var cursors = new int[bucket - first];
                    for (var b = first; b < bucket; b++)
                    {
                        cursors[b - first] = (int)(bucketStarts[b] - batchStart);
                    }
                    for (long p = 0; p < length; p++)
                    {
                        if (t[p] <= Tokenizer.OffGrid)
                        {
                            var b = t[p] * SecondTokens + t[p + 1];
                            if (b >= first && b < bucket)
                            {
                                positions[cursors[b - first]++] = (uint)p;
                            }
                        }
                    }

                    Parallel.For(first, bucket, new ParallelOptions { CancellationToken = cancellation }, b =>
                    {
                        var size = (int)(bucketStarts[b + 1] - bucketStarts[b]);
                        // Suffixes of a note followed by END are equal; deeper tokens belong to the next text.
                        if (size > 1 && b % SecondTokens != Tokenizer.End)
                        {
                            sorter.Sort(positions, (int)(bucketStarts[b] - batchStart), size);
                        }
                    });

                    for (var done = 0; done < count;)
                    {
                        var chunk = Math.Min(count - done, bytes.Length / 4);
                        Buffer.BlockCopy(positions, done * 4, bytes, 0, chunk * 4);
                        output.Write(bytes, 0, chunk * 4);
                        done += chunk;
                    }
                    output.Flush();
                    progress?.Report((double)bucketStarts[bucket] / total);
                }
            }

            var finalPath = Path.Combine(directory, IndexFiles.SuffixArray);
            File.Delete(finalPath);
            File.Move(partialPath, finalPath);
        }

        /// <summary>
        /// Opens <c>sa.bin.partial</c> for appending. A partial file of the same depth is cut back to the
        /// last whole bucket and continued from there; <paramref name="bucket"/> is the first bucket to write.
        /// </summary>
        private static FileStream OpenPartial(string path, int depth, long[] bucketStarts, out int bucket)
        {
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1 << 16);
            try
            {
                var header = new byte[IndexFiles.SuffixArrayHeader];
                long written = -1;
                if (stream.Length >= header.Length && stream.Read(header, 0, header.Length) == header.Length
                    && BitConverter.ToUInt32(header, 0) == IndexFiles.SuffixArrayMagic && BitConverter.ToInt32(header, 4) == depth)
                {
                    written = (stream.Length - header.Length) / 4;
                }
                if (written < 0 || written > bucketStarts[BucketCount])
                {
                    stream.SetLength(0);
                    var writer = new BinaryWriter(stream);
                    writer.Write(IndexFiles.SuffixArrayMagic);
                    writer.Write(depth);
                    writer.Flush();
                    written = 0;
                }

                // The first bucket not wholly written; empty buckets before it count as written.
                bucket = 0;
                while (bucket < BucketCount && bucketStarts[bucket + 1] <= written)
                {
                    bucket++;
                }
                stream.SetLength(IndexFiles.SuffixArrayHeader + bucketStarts[bucket] * 4);
                stream.Position = stream.Length;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        /// <summary>Multikey quicksort of suffixes that share their first two tokens.</summary>
        private sealed unsafe class BucketSorter
        {
            private const int InsertionSortBelow = 16;

            private readonly byte* _tokens;
            private readonly int _depth;

            public BucketSorter(byte* tokens, int depth)
            {
                _tokens = tokens;
                _depth = depth;
            }

            public void Sort(uint[] a, int start, int count)
            {
                var stack = new Stack<(int Lo, int Hi, int Depth)>();
                stack.Push((start, start + count, 2));
                while (stack.Count > 0)
                {
                    var (lo, hi, d) = stack.Pop();
                    // The equal part continues one token deeper in this loop; the others go on the stack.
                    while (hi - lo > 1 && d < _depth)
                    {
                        if (hi - lo < InsertionSortBelow)
                        {
                            InsertionSort(a, lo, hi, d);
                            break;
                        }
                        var pivot = Median(At(a[lo], d), At(a[lo + (hi - lo) / 2], d), At(a[hi - 1], d));
                        int lt = lo, i = lo, gt = hi;
                        while (i < gt)
                        {
                            var c = At(a[i], d);
                            if (c < pivot)
                            {
                                (a[lt], a[i]) = (a[i], a[lt]);
                                lt++;
                                i++;
                            }
                            else if (c > pivot)
                            {
                                gt--;
                                (a[gt], a[i]) = (a[i], a[gt]);
                            }
                            else
                            {
                                i++;
                            }
                        }
                        stack.Push((lo, lt, d));
                        stack.Push((gt, hi, d));
                        if (pivot == Tokenizer.End)
                        {
                            // Equal through the end of their texts.
                            break;
                        }
                        lo = lt;
                        hi = gt;
                        d++;
                    }
                }
            }

            private void InsertionSort(uint[] a, int lo, int hi, int d)
            {
                for (var i = lo + 1; i < hi; i++)
                {
                    var item = a[i];
                    var j = i;
                    while (j > lo && Compare(a[j - 1], item, d) > 0)
                    {
                        a[j] = a[j - 1];
                        j--;
                    }
                    a[j] = item;
                }
            }

            private int Compare(uint x, uint y, int d)
            {
                for (; d < _depth; d++)
                {
                    int cx = At(x, d), cy = At(y, d);
                    if (cx != cy)
                    {
                        return cx - cy;
                    }
                    if (cx == Tokenizer.End)
                    {
                        return 0;
                    }
                }
                return 0;
            }

            private byte At(uint position, int d) => _tokens[position + (long)d];

            private static byte Median(byte a, byte b, byte c) =>
                a < b ? (b < c ? b : a < c ? c : a) : (a < c ? a : b < c ? c : b);
        }
    }
}

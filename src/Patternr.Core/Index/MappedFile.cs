using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace Patternr.Core.Index
{
    /// <summary>A whole file mapped read-only into memory; the OS pages it in on demand.</summary>
    internal sealed unsafe class MappedFile : IDisposable
    {
        private readonly MemoryMappedFile? _file;
        private readonly MemoryMappedViewAccessor? _view;

        public MappedFile(string path)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Length = stream.Length;
            if (Length == 0)
            {
                // An empty file can't be mapped.
                stream.Dispose();
                return;
            }
            try
            {
                _file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
                _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                byte* pointer = null;
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
                Pointer = pointer + _view.PointerOffset;
            }
            catch
            {
                Dispose();
                stream.Dispose();
                throw;
            }
        }

        /// <summary>The first byte; null for an empty file.</summary>
        public byte* Pointer { get; }

        public long Length { get; }

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_view is not null && Pointer != null)
            {
                _view.SafeMemoryMappedViewHandle.ReleasePointer();
            }
            _view?.Dispose();
            _file?.Dispose();
        }
    }
}

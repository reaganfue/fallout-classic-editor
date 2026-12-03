using System;
using System.IO;
using System.Text;
using System.Threading;

namespace FalloutItemEditor
{
    internal sealed class GameWriteLock : IDisposable
    {
        private readonly Mutex mutex;

        private GameWriteLock(Mutex held)
        {
            mutex = held;
        }

        internal static GameWriteLock Acquire(string gameRoot)
        {
            string root = Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar);
            string key = "Local\\FalloutWorkshopGame-" + PrototypeFields.Hash(Encoding.UTF8.GetBytes(root.ToUpperInvariant()));
            var mutex = new Mutex(false, key);
            try
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                    throw new IOException("另一個視窗正在寫入這套遊戲。請稍後再試。");
                return new GameWriteLock(mutex);
            }
            catch
            {
                mutex.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }
        }
    }
}

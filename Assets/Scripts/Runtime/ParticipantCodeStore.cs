using System;
using System.IO;
using System.Text;

namespace CapstoneDesign.Runtime
{
    // Public survey code only. The binding is a hash, never the bearer itself.
    public static class ParticipantCodeStore
    {
        public const string FileName = "participant-code.txt";
        public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";
        public static bool Valid(string code)
        {
            if (code == null || code.Length != 4) return false;
            foreach (char ch in code) if (Alphabet.IndexOf(ch) < 0) return false;
            return true;
        }
        public static string Read(string directory, string binding)
        {
            try
            {
                string path = Path.Combine(directory, FileName);
                if (!File.Exists(path) || new FileInfo(path).Length > 512) return null;
                var lines = File.ReadAllLines(path);
                return lines.Length == 2 && lines[0] == binding && Valid(lines[1]) ? lines[1] : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        public static void Clear(string directory)
        {
            foreach(string suffix in new[]{"", ".tmp", ".bak", ".new"})
            {
                string path=Path.Combine(directory,FileName+suffix);
                File.Delete(path);
                if(File.Exists(path)||Directory.Exists(path))throw new IOException("Survey code deletion pending.");
            }
        }
        public static void Save(string directory, string binding, string code)
        {
            if (!Valid(code) || string.IsNullOrEmpty(binding) || binding.Length > 256
                || binding.Contains("\n") || binding.Contains("\r")) throw new ArgumentException("Invalid survey code record.");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, FileName), pending = path + ".tmp";
            var bytes = Encoding.UTF8.GetBytes(binding + "\n" + code);
            using (var stream = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
            if (Read(directory, binding) != code) throw new IOException("Survey code verification failed.");
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace CapstoneDesign.Runtime
{
    [Serializable]
    internal sealed class StudyAssignmentCache
    {
        internal const string FileName = "participant-study.json";
        const int MaxBytes = 65536;

        // Binding is the existing endpoint/token fingerprint, never the token.
        public string binding;
        public StudyAssignment study;
        public string[] prior_study_ids;

        internal static StudyAssignmentCache Read(string directory, string binding)
        {
            try
            {
                string path = Path.Combine(directory, FileName);
                if (!File.Exists(path) || new FileInfo(path).Length > MaxBytes) return null;
                var record = JsonUtility.FromJson<StudyAssignmentCache>(File.ReadAllText(path));
                return record != null && record.Valid(binding) ? record : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }

        bool Valid(string expectedBinding) =>
            binding == expectedBinding && study != null && study.Valid() &&
            prior_study_ids != null && prior_study_ids.All(id => id != study.id && StudyAssignment.ValidId(id)) &&
            prior_study_ids.Distinct(StringComparer.Ordinal).Count() == prior_study_ids.Length;

        internal static StudyAssignmentCache SaveReplacement(string directory, string binding,
            StudyAssignmentCache current, StudyAssignment incoming, long now)
        {
            if (incoming == null || !incoming.Valid()) return current;

            string[] priorIds = Array.Empty<string>();
            if (current != null)
            {
                // Keep the existing assignment on conflicting responses, and
                // retain known IDs so an old assignment cannot later be reused.
                if (current.study.id == incoming.id || current.prior_study_ids.Contains(incoming.id) ||
                    now < current.study.ends_utc_ms || incoming.starts_utc_ms < current.study.ends_utc_ms)
                    return current;
                priorIds = current.prior_study_ids.Concat(new[] { current.study.id }).ToArray();
            }

            var next = new StudyAssignmentCache { binding = binding, study = incoming.Copy(), prior_study_ids = priorIds };
            var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(next));
            if (bytes.Length > MaxBytes) throw new IOException("Study cache exceeds its size limit.");

            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, FileName);
            string pending = path + ".tmp";
            using (var stream = new FileStream(pending, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
            return next;
        }

        internal static void Clear(string directory)
        {
            foreach (string suffix in new[] { "", ".tmp", ".bak", ".new" })
                File.Delete(Path.Combine(directory, FileName + suffix));
        }
    }
}

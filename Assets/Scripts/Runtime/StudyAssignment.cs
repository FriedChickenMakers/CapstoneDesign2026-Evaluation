using System;
using System.Text.RegularExpressions;

namespace CapstoneDesign.Runtime
{
    // The wire names are shared with the authenticated participant-code endpoint.
    [Serializable]
    public sealed class StudyAssignment
    {
        const long DayMilliseconds = 86400000;
        const long LatestUnixMilliseconds = 253402300799999L;

        public string id;
        public string arm;
        public long starts_utc_ms;
        public long ends_utc_ms;

        public bool IsControl => arm == "control";

        internal static bool ValidId(string value) =>
            value != null && Regex.IsMatch(value, @"\A[A-Za-z0-9._-]{1,48}\z");

        public bool Valid()
        {
            if (!ValidId(id) || (!IsControl && arm != "personalized") ||
                starts_utc_ms <= 0 || ends_utc_ms <= starts_utc_ms || ends_utc_ms > LatestUnixMilliseconds)
                return false;

            long duration = ends_utc_ms - starts_utc_ms;
            return duration >= 14 * DayMilliseconds && duration <= 90 * DayMilliseconds;
        }

        public bool Applies(long utcMs) => Valid() && utcMs >= starts_utc_ms && utcMs < ends_utc_ms;

        public StudyAssignment Copy() => new StudyAssignment
        {
            id = id,
            arm = arm,
            starts_utc_ms = starts_utc_ms,
            ends_utc_ms = ends_utc_ms
        };

        internal static bool Same(StudyAssignment left, StudyAssignment right) =>
            ReferenceEquals(left, right) || (left != null && right != null &&
                left.id == right.id && left.arm == right.arm &&
                left.starts_utc_ms == right.starts_utc_ms && left.ends_utc_ms == right.ends_utc_ms);
    }
}

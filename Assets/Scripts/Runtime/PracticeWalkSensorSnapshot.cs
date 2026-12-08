using System;

namespace CapstoneDesign.Runtime
{
    [Serializable]
    public sealed class PracticeWalkSensorSnapshot
    {
        public string sessionId = "", status = "NO_DATA", source = "", sensorType = "", message = "";
        public long queryStartEpochMs, count;
        public bool tracking;
        public PlatformStatus ParsedStatus => PlatformStatusParser.Parse(status);
    }
}

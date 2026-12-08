using System;
using System.Collections;
using System.Text;
using CapstoneDesign.Runtime.Personalization;
using UnityEngine;
using UnityEngine.Networking;

namespace CapstoneDesign.Runtime
{
    public sealed partial class PersonalizationClient
    {
        [Serializable] sealed class CodeResponse
        {
            public string participant_code;
            public StudyAssignment study;
            public bool process_exit_v1;
        }
        [Serializable] sealed class RegistrationBody { public string token, app_version; }
        [Serializable] sealed class RegistrationResponse { public bool registered; }
        [Serializable] sealed class RegistrationError { public string error; }

        const float ParticipantCodeRecheckSeconds = 120f;
        string participantCode;
        StudyAssignmentCache studyCache;
        bool processExitSupported;
        bool nativeStudySynchronized;
        long nativeStudyStarts, nativeStudyEnds;
        float nextParticipantCodeCheck;
        bool serverRevocationPending, participantCodeErasurePending;

        // Temporary network failures do not hide a valid code. A confirmed
        // withdrawal, identity replacement or full reset must hide it.
        public string ParticipantCode => !localResetBlocked && enrollment != null && queue != null
            && !DeletionPending && !EnrollmentRevoked
            && queue.BoundTo(EventQueue.Fingerprint(enrollment.endpoint, enrollment.token)) ? participantCode : null;

        public StudyAssignment ActiveStudy
        {
            get
            {
                var study = studyCache?.study;
                return study != null && Consented && study.Applies(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                    ? study.Copy() : null;
            }
        }

        void LoadParticipantCode()
        {
            nextParticipantCodeCheck = 0;
            processExitSupported = false;
            studyCache = null;
            if (EnrollmentRevoked || DeletionPending)
            {
                participantCode = null;
                participantCodeErasurePending = EnrollmentRevoked;
                return;
            }
            string directory = PrivateDirectory();
            string binding = EventQueue.Fingerprint(enrollment.endpoint, enrollment.token);
            participantCode = ParticipantCodeStore.Read(directory, binding);
            studyCache = StudyAssignmentCache.Read(directory, binding);
        }

        void ApplyParticipantCodeResponse(CodeResponse response)
        {
            if (response == null || !ParticipantCodeStore.Valid(response.participant_code)) return;

            // This enrollment's first durable code is its survey linkage.
            // A conflicting server response cannot overwrite it or assign an arm.
            if (ParticipantCodeStore.Valid(participantCode) && participantCode != response.participant_code)
                return;

            string directory = PrivateDirectory();
            string binding = EventQueue.Fingerprint(enrollment.endpoint, enrollment.token);
            if (participantCode != response.participant_code)
            {
                ParticipantCodeStore.Save(directory, binding, response.participant_code);
                participantCode = response.participant_code;
            }
            processExitSupported = response.process_exit_v1;
            studyCache = StudyAssignmentCache.SaveReplacement(directory, binding, studyCache,
                response.study, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            SynchronizeNativeStudy();
        }

        void SynchronizeNativeStudy()
        {
            var study = studyCache?.study;
            // Send the whole window, including a future start. Native reminders
            // evaluate their own current clock without requiring Unity to run.
            bool control = study != null && study.IsControl && Consented &&
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() < study.ends_utc_ms;
            long starts = control ? study.starts_utc_ms : 0L;
            long ends = control ? study.ends_utc_ms : 0L;
            if (nativeStudySynchronized && nativeStudyStarts == starts && nativeStudyEnds == ends) return;
            try
            {
                var result = JsonUtility.FromJson<MeasurementResult>(MeasurementCall("configureStudyReminders", starts, ends));
                if (result?.ok != true) return;
                nativeStudySynchronized = true;
                nativeStudyStarts = starts;
                nativeStudyEnds = ends;
            }
            catch (Exception) { /* Retry on the next native synchronization tick. */ }
        }

        static void ClearParticipantCaches(string directory)
        {
            try { ParticipantCodeStore.Clear(directory); }
            finally { StudyAssignmentCache.Clear(directory); }
        }

        bool HandleParticipantCodeRevocation(UnityWebRequest request)
        {
            if (request.responseCode != 403) return false;
            RegistrationError response;
            try { response = JsonUtility.FromJson<RegistrationError>(request.downloadHandler.text); }
            catch (Exception) { return false; }
            if (response?.error != "enrollment_revoked") return false;

            // Clear display before any file or native operations that can fail.
            participantCode = null;
            studyCache = null;
            serverRevocationPending = true;
            participantCodeErasurePending = true;
            policy = new ResponsePolicy();
            policyLoaded = false;
            status = "참가 등록 폐기됨";
            PersistParticipantCodeRevocation();
            SynchronizeNativeStudy();
            SynchronizeMeasurementConsent(forceDisable: true);
            return true;
        }

        void PersistParticipantCodeRevocation()
        {
            if (serverRevocationPending)
            {
                try
                {
                    queue.ConfirmServerRevocation();
                    serverRevocationPending = false;
                }
                catch (Exception) { /* Retry on the next local synchronization tick. */ }
            }
            if (participantCodeErasurePending)
            {
                try
                {
                    ClearParticipantCaches(PrivateDirectory());
                    participantCodeErasurePending = false;
                }
                catch (Exception) { /* Keep the code hidden while retrying file removal. */ }
            }
        }

        IEnumerator SynchronizeParticipantCode(int generation)
        {
            if (Time.unscaledTime < nextParticipantCodeCheck || !Consented || DeletionPending || EnrollmentRevoked)
                yield break;

            bool hasCachedCode = ParticipantCodeStore.Valid(participantCode);
            if (hasCachedCode) nextParticipantCodeCheck = Time.unscaledTime + ParticipantCodeRecheckSeconds;
            // Fresh installs can register before WorkManager runs. A previously
            // issued code only needs a bearer GET, including on cold launch.
            if (!hasCachedCode && AutomaticEnrollment.IsLowerHex64(enrollment.automaticEnrollmentKey)
                && AutomaticEnrollment.IsLowerHex64(enrollment.token))
            {
                using (var request = new UnityWebRequest(enrollment.endpoint + "/enrollments", "POST"))
                {
                    request.downloadHandler = new DownloadHandlerBuffer();
                    request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(
                        new RegistrationBody { token = enrollment.token, app_version = Application.version })));
                    request.SetRequestHeader("Content-Type", "application/json");
                    request.SetRequestHeader("X-Enrollment-Key", enrollment.automaticEnrollmentKey);
                    request.redirectLimit = 0;
                    request.timeout = 10;
                    activeRequest = request;
                    yield return request.SendWebRequest();
                    if (generation != localResetGeneration || !Consented || DeletionPending || EnrollmentRevoked) yield break;
                    if (HandleParticipantCodeRevocation(request)) yield break;
                    // An existing participant can still use its bearer after
                    // the shared registration key rotates.
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        RegistrationResponse response = null;
                        try { response = JsonUtility.FromJson<RegistrationResponse>(request.downloadHandler.text); }
                        catch (Exception) { }
                        if (response == null || !response.registered) yield break;
                    }
                }
            }

            using (var request = Request("GET", "/participant/code"))
            {
                if (hasCachedCode) request.SetRequestHeader("X-Participant-Code", participantCode);
                yield return request.SendWebRequest();
                if (generation != localResetGeneration || !Consented || DeletionPending || EnrollmentRevoked) yield break;
                // A 409 participant_code_conflict is retried like other non-terminal errors.
                // The enrollment's confirmed code and study assignment remain pinned.
                if (HandleParticipantCodeRevocation(request) || request.result != UnityWebRequest.Result.Success)
                    yield break;
                try
                {
                    var response = JsonUtility.FromJson<CodeResponse>(request.downloadHandler.text);
                    ApplyParticipantCodeResponse(response);
                    if (ParticipantCodeStore.Valid(participantCode))
                        nextParticipantCodeCheck = Time.unscaledTime + ParticipantCodeRecheckSeconds;
                }
                catch (Exception) { /* Keep the last verified offline code and retry later. */ }
            }
        }
    }
}

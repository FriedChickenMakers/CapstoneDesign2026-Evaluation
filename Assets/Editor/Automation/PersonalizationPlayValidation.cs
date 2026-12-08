using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using CapstoneDesign.Runtime;
using CapstoneDesign.Runtime.Personalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CapstoneDesign.EditorTools
{
    // The network client is deliberately recreated during this gate. Its own
    // GameObject therefore cannot own the validation coroutine.
    public sealed class PersonalizationPlayValidationRunner : MonoBehaviour { }

    // Run only through test-personalization-play.py: the server validates its
    // own database before permitting withdrawal, so a local queue drain alone
    // cannot be mistaken for successful delivery.
    [InitializeOnLoad]
    public static class PersonalizationPlayValidation
    {
        const string Key = "Capstone.PersonalizationPlayValidation";
        [Serializable] sealed class Enrollment { public string endpoint, token; }
        [Serializable] sealed class ParticipantCodeReply
        {
            public string participant_code;
            public StudyAssignment study;
        }
        [Serializable] sealed class Report
        {
            public string status;
            public List<string> checks = new List<string>();
            public string error;
        }
        static Report report;
        static bool finishing;
        static string Control => Environment.GetEnvironmentVariable("CAPSTONE_PERSONALIZATION_TEST_CONTROL");

        static PersonalizationPlayValidation()
        {
            if (SessionState.GetBool(Key, false)) EditorApplication.update += WaitForPlay;
        }
        public static void Start()
        {
            string root = Environment.GetEnvironmentVariable("CAPSTONE_PERSONALIZATION_TEST_ROOT");
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(Control) ||
                !Directory.Exists(root) || !Directory.Exists(Control) ||
                !File.Exists(Path.Combine(root, "personalization-enrollment.json")))
                throw new InvalidOperationException("The isolated personalization runner is required.");
            SessionState.SetBool(Key, true);
            SessionState.SetFloat(Key + ".Deadline", (float)EditorApplication.timeSinceStartup + 180);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorApplication.update -= WaitForPlay;
            EditorApplication.update += WaitForPlay;
            EditorApplication.EnterPlaymode();
        }
        static void WaitForPlay()
        {
            if (Expired()) { Finish(new TimeoutException("Play startup deadline exceeded")); return; }
            if (!EditorApplication.isPlaying) return;
            Application.runInBackground = true;
            EditorApplication.update -= WaitForPlay;
            EditorApplication.update += WatchRun;
            report = new Report();
            new GameObject("Isolated registration validation").AddComponent<PersonalizationPlayValidationRunner>().StartCoroutine(Guarded());
        }
        static bool Expired() => EditorApplication.timeSinceStartup > SessionState.GetFloat(Key + ".Deadline", 0);
        static void WatchRun()
        {
            if (Expired()) Finish(new TimeoutException("Network/registration deadline exceeded"));
        }
        static IEnumerator Guarded()
        {
            var steps = Steps();
            while (!finishing)
            {
                object next = null;
                bool moved = false;
                Exception failure = null;
                try { moved = steps.MoveNext(); if (moved) next = steps.Current; }
                catch (Exception error) { failure = error; }
                if (failure != null) { Finish(failure); yield break; }
                if (!moved) { Finish(null); yield break; }
                yield return next;
            }
        }
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            report.checks.Add(name);
        }
        static void Marker(string name, string value)
        {
            string path = Path.Combine(Control, name);
            File.WriteAllText(path + ".pending", value);
            File.Move(path + ".pending", path);
        }
        static void ApplySyntheticParticipantCodeReply(PersonalizationClient client, string code, StudyAssignment study)
        {
            var type = typeof(PersonalizationClient);
            var replyType = type.GetNestedType("CodeResponse", System.Reflection.BindingFlags.NonPublic);
            var apply = type.GetMethod("ApplyParticipantCodeResponse",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var wireValue = JsonUtility.ToJson(new ParticipantCodeReply { participant_code = code, study = study });
            apply.Invoke(client, new[] { JsonUtility.FromJson(wireValue, replyType) });
        }

        static IEnumerator Steps()
        {
            string root = Environment.GetEnvironmentVariable("CAPSTONE_PERSONALIZATION_TEST_ROOT");
            string enrollment = Path.Combine(root, "personalization-enrollment.json");
            string heldEnrollment = enrollment + ".held";
            File.Move(enrollment, heldEnrollment);
            var client = PersonalizationClient.Instance;
            Check(!client.Configured && !client.Consented && !client.MeasurementConsented && client.PendingCount == 0,
                "unregistered-install-does-not-collect");
            Check(!client.Record("recommendation_shown", Guid.NewGuid().ToString("N"), "course:MBCT2W01",
                new[] { 1f, .5f, .25f, 1f }, "local-rules-v1"), "unregistered-install-cannot-record");
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            File.Move(heldEnrollment, enrollment);
            string queuePath = Path.Combine(root, "behavior-queue.xml");
            var store = new FileEventQueueStore(queuePath);
            var registration = JsonUtility.FromJson<Enrollment>(File.ReadAllText(enrollment));
            new EventQueue(store).Bind(EventQueue.Fingerprint(registration.endpoint.TrimEnd('/'), registration.token));
            // Block the real store's atomic temporary file, not a fake return
            // value. Binding already exists so activation is the failing write.
            Directory.CreateDirectory(queuePath + ".tmp");
            client = PersonalizationClient.Instance;
            Check(client.Configured && client.PendingCount == 0 && !client.EnrollmentRevoked,
                "configured-with-explicit-test-root");
            Check(!client.Consented && !client.MeasurementConsented && !store.Load().Enabled,
                "activation-write-failure-keeps-collection-disabled");
            long recoveredAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Directory.Delete(queuePath + ".tmp");
            float retryDeadline = Time.realtimeSinceStartup + 8;
            while (!client.MeasurementConsented && Time.realtimeSinceStartup < retryDeadline) yield return null;
            Check(client.Consented && client.MeasurementConsented && store.Load().ConsentStartedUtcMs >= recoveredAt,
                "activation-retries-after-storage-recovers");
            Check(client.Consented && client.MeasurementConsented, "registered-start-enables-collection-without-ui");
            var activated = store.Load();
            Check(activated.ConsentStartedUtcMs > 0 && activated.MeasurementConsentUtcMs >= activated.ConsentStartedUtcMs,
                "first-activation-boundaries-persisted");
            // An unavailable registration/queue is not a withdrawal. Exercise real
            // read failures, then recover in the same client without reopening UI.
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            var savedQueue=File.ReadAllBytes(queuePath);
            string heldQueue=queuePath+".held";
            File.Move(queuePath,heldQueue);Directory.CreateDirectory(queuePath);
            client=PersonalizationClient.Instance;
            Check(!client.Configured && !client.Consented,"queue-read-failure-suspends-registration");
            yield return new WaitForSecondsRealtime(3.2f);
            Check(Directory.Exists(queuePath) && File.Exists(heldQueue),"failed-queue-is-preserved-for-recovery");
            Directory.Delete(queuePath);File.Move(heldQueue,queuePath);File.Delete(queuePath+".tmp");
            retryDeadline=Time.realtimeSinceStartup+8;
            while(!client.MeasurementConsented && Time.realtimeSinceStartup<retryDeadline)yield return null;
            Check(client.MeasurementConsented && store.Load().MeasurementConsentUtcMs==activated.MeasurementConsentUtcMs,
                "queue-read-retry-preserves-collection-boundary");
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            string savedEnrollment=File.ReadAllText(enrollment);
            File.WriteAllText(enrollment,"{ invalid synthetic registration");
            client=PersonalizationClient.Instance;
            Check(!client.Configured,"invalid-registration-suspends-collection");
            yield return new WaitForSecondsRealtime(3.2f);
            Check(System.Linq.Enumerable.SequenceEqual(savedQueue,File.ReadAllBytes(queuePath)),
                "invalid-registration-does-not-clear-durable-queue");
            File.WriteAllText(enrollment,savedEnrollment);
            retryDeadline=Time.realtimeSinceStartup+8;
            while(!client.MeasurementConsented && Time.realtimeSinceStartup<retryDeadline)yield return null;
            Check(client.MeasurementConsented && store.Load().MeasurementConsentUtcMs==activated.MeasurementConsentUtcMs,
                "registration-retry-preserves-collection-boundary");
            var hook=typeof(PersonalizationClient).GetField("measurementCallOverride",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            var shownCalls=new List<object[]>();bool failShown=true;
            var visitCalls=new List<string>();bool failVisit=false;string visitFailure=null;
            Func<string,object[],string> transport=(method,args)=> {
                if(method=="recordMeasuredAppSession")
                {visitCalls.Add((string)args[0]);if(visitFailure!=null)return "{\"ok\":false,\"failure\":\""+visitFailure+"\"}";
                    if(failVisit){failVisit=false;return "{\"ok\":false}";}}
                if(method=="recordMeasuredFocusRecommendation" && (string)args[0]=="focus_recommendation_shown")
                {shownCalls.Add((object[])args.Clone());if(failShown){failShown=false;return "{\"ok\":false}";}}
                return method=="getMeasurementBatch"?"{}":"{\"ok\":true}";
            };
            hook.SetValue(null,transport);
            try
            {
                var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                var visit=typeof(PersonalizationClient).GetMethod("RecordMeasuredAppVisit",flags);
                var pause=typeof(PersonalizationClient).GetMethod("OnApplicationPause",flags);
                var measured=typeof(PersonalizationClient).GetField("measuredAppVisit",flags);
                var pausedAt=typeof(PersonalizationClient).GetField("appPausedAt",flags);
                measured.SetValue(client,null);failVisit=true;
                visit.Invoke(client,null);visit.Invoke(client,null);visit.Invoke(client,null);
                Check(visitCalls.Count==2 && visitCalls[0]==visitCalls[1],"app-visit-failed-write-retries-same-random-key-once");
                pause.Invoke(client,new object[]{true});visit.Invoke(client,null);
                pause.Invoke(client,new object[]{false});visit.Invoke(client,null);
                Check(visitCalls.Count==2,"short-interruption-does-not-inflate-app-visits");
                pause.Invoke(client,new object[]{true});
                typeof(PersonalizationClient).GetMethod("ResumeMeasuredAppVisit",flags).Invoke(client,new object[]{(double)pausedAt.GetValue(client)+31});
                visit.Invoke(client,null);visit.Invoke(client,null);
                Check(visitCalls.Count==3 && visitCalls[2]!=visitCalls[1],"foreground-after-thirty-seconds-starts-new-visit");
                measured.SetValue(client,null);visitFailure="capacity";
                visit.Invoke(client,null);visit.Invoke(client,null);visit.Invoke(client,null);
                Check(visitCalls.Count==4,"app-visit-capacity-does-not-loop-or-inflate-drop-counter");
                pause.Invoke(client,new object[]{true});
                typeof(PersonalizationClient).GetMethod("ResumeMeasuredAppVisit",flags).Invoke(client,new object[]{(double)pausedAt.GetValue(client)+31});
                visitFailure="storage";visit.Invoke(client,null);visit.Invoke(client,null);
                visitFailure=null;visit.Invoke(client,null);visit.Invoke(client,null);
                Check(visitCalls.Count==7 && visitCalls[4]==visitCalls[5] && visitCalls[5]==visitCalls[6]
                    && visitCalls[4]!=visitCalls[3],"new-app-visit-retains-transient-storage-retry-after-rejected-visit");
                var shownAt=DateTimeOffset.UtcNow;
                string decision=Guid.NewGuid().ToString("N");
                var exposure=new CapstoneDesign.Runtime.LocalState.FocusRecommendationExposure {
                    DecisionId=decision,MissionId="free-mission:M03",PolicyId="focus-additional-history-preference-v2",
                    Reason="catalog-default-no-history",ShownUtc=shownAt.ToString("O")};
                Check(!client.RecordMeasuredFocusExposure(exposure),"shown-write-failure-not-acknowledged");
                exposure.ShownUtc=shownAt.AddHours(1).ToString("O"); // caller mutation cannot change the retry evidence
                retryDeadline=Time.realtimeSinceStartup+8;
                while(shownCalls.Count<2 && Time.realtimeSinceStartup<retryDeadline)yield return null;
                Check(shownCalls.Count==2 && (string)shownCalls[1][1]==decision && (long)shownCalls[1][7]==shownAt.ToUnixTimeMilliseconds(),
                    "shown-retry-retains-original-decision-and-observed-time");
                yield return new WaitForSecondsRealtime(3.2f);
                Check(shownCalls.Count==2,"acknowledged-shown-stops-client-retries");
                exposure.ShownUtc=shownAt.ToString("O");
                client.RecordMeasuredSession(new CapstoneDesign.Runtime.LocalState.ActivitySession {
                    SessionId=Guid.NewGuid().ToString("N"),MissionId="free-mission:M02",SelectedUtc=DateTimeOffset.UtcNow.ToString("O"),
                    FocusRecommendationExposure=exposure});
                Check(shownCalls.Count==3 && (long)shownCalls[2][7]==shownAt.ToUnixTimeMilliseconds(),
                    "saved-visible-snapshot-restores-shown-without-fabricating-selection-time");
                foreach(string rejection in new[]{"capacity","invalid"})
                {
                    int rejectedCalls=0;
                    Func<string,object[],string> rejectTransport=(method,args)=> {
                        if(method=="recordMeasuredFocusRecommendation")
                        {rejectedCalls++;return "{\"ok\":false,\"failure\":\""+rejection+"\"}";}
                        return "{\"ok\":true}";
                    };
                    hook.SetValue(null,rejectTransport);
                    var rejected=JsonUtility.FromJson<CapstoneDesign.Runtime.LocalState.FocusRecommendationExposure>(JsonUtility.ToJson(exposure));rejected.DecisionId=Guid.NewGuid().ToString("N");
                    Check(!client.RecordMeasuredFocusExposure(rejected),"shown-"+rejection+"-not-acknowledged");
                    client.RecordMeasuredFocusExposure(rejected);
                    yield return new WaitForSecondsRealtime(3.2f);
                    Check(rejectedCalls==1,"shown-"+rejection+"-does-not-loop-or-inflate-drop-counter");
                }
                int transientCalls=0;
                Func<string,object[],string> storageTransport=(method,args)=> {
                    if(method=="recordMeasuredFocusRecommendation")
                    {transientCalls++;return "{\"ok\":false,\"failure\":\"storage\"}";}
                    return "{\"ok\":true}";
                };
                hook.SetValue(null,storageTransport);
                var transient=JsonUtility.FromJson<CapstoneDesign.Runtime.LocalState.FocusRecommendationExposure>(JsonUtility.ToJson(exposure));transient.DecisionId=Guid.NewGuid().ToString("N");
                client.RecordMeasuredFocusExposure(transient);client.RecordMeasuredFocusExposure(transient);
                Check(transientCalls==1,"shown-transient-retry-respects-first-backoff");
                retryDeadline=Time.realtimeSinceStartup+8;
                while(transientCalls<2 && Time.realtimeSinceStartup<retryDeadline)yield return null;
                yield return new WaitForSecondsRealtime(3.2f);
                Check(transientCalls==2,"shown-repeated-storage-failure-backs-off-exponentially");
            }
            finally {hook.SetValue(null,null);}
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            // Also exercise a registered behavior-only state: retry must add
            // the missing measurement boundary without moving its earlier one.
            var behaviorOnly = store.Load();
            behaviorOnly.MeasurementConsentUtcMs = 0;
            store.Save(behaviorOnly);
            Directory.CreateDirectory(queuePath + ".tmp");
            client = PersonalizationClient.Instance;
            Check(client.Consented && !client.MeasurementConsented && store.Load().MeasurementConsentUtcMs == 0,
                "measurement-write-failure-keeps-measurements-disabled");
            recoveredAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Directory.Delete(queuePath + ".tmp");
            retryDeadline = Time.realtimeSinceStartup + 8;
            while (!client.MeasurementConsented && Time.realtimeSinceStartup < retryDeadline) yield return null;
            var measurementRecovered = store.Load();
            Check(client.MeasurementConsented && measurementRecovered.ConsentStartedUtcMs == activated.ConsentStartedUtcMs
                && measurementRecovered.MeasurementConsentUtcMs >= recoveredAt,
                "measurement-activation-retries-preserving-original-boundary");
            activated = measurementRecovered;
            yield return new WaitForSecondsRealtime(.05f);
            int originalId = client.GetInstanceID();
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            client = PersonalizationClient.Instance;
            var reopened = store.Load();
            Check(client.GetInstanceID() != originalId && client.Consented && client.MeasurementConsented
                && reopened.ConsentStartedUtcMs == activated.ConsentStartedUtcMs
                && reopened.MeasurementConsentUtcMs == activated.MeasurementConsentUtcMs,
                "client-recreation-preserves-activation-boundaries");
            // Queue before yielding: Update must send this event in its first cycle.
            Check(client.Record("recommendation_shown", Guid.NewGuid().ToString("N"), "course:MBCT2W01",
                new[] { 1f, .5f, .25f, 1f }, "local-rules-v1") && client.PendingCount == 1,
                "synthetic-event-queued");
            while (client.PendingCount != 0) yield return null;
            Check(client.Consented && !client.DeletionPending, "upload-acknowledged");
            Check(ParticipantCodeStore.Valid(client.ParticipantCode), "participant-code-issued-over-authenticated-http");
            string surveyCode=client.ParticipantCode;
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            client=PersonalizationClient.Instance;
            Check(client.ParticipantCode==surveyCode,"participant-code-restored-before-network-on-restart");
            Marker("uploaded.json", "{\"status\":\"uploaded\"}");
            while (!File.Exists(Path.Combine(Control, "server-upload-confirmed.json"))) yield return null;
            Check(File.ReadAllText(Path.Combine(Control, "server-upload-confirmed.json")).Contains("confirmed"),
                "server-upload-confirmed");
            // The real loopback server assigned surveyCode above. Inject an
            // optional lease as the authenticated-response parser would see
            // it so the default fixture never needs an active study policy.
            string studyPath = Path.Combine(root, "participant-study.json");
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var study = new StudyAssignment { id = "synthetic-study", arm = "control",
                starts_utc_ms = now - 86400000L, ends_utc_ms = now + 13 * 86400000L };
            Check(client.ActiveStudy == null && study.Applies(study.starts_utc_ms) && !study.Applies(study.ends_utc_ms),
                "study-unassigned-default-and-exclusive-end");
            const string codeA = "AAAA", codeB = "BBBB";
            string conflictingCode = surveyCode == codeA ? codeB : codeA;
            ApplySyntheticParticipantCodeReply(client, conflictingCode, study);
            Check(client.ParticipantCode == surveyCode && client.ActiveStudy == null && !File.Exists(studyPath),
                "conflicting-code-cannot-overwrite-survey-link-or-assign-study");
            ApplySyntheticParticipantCodeReply(client, surveyCode, study);
            var copy = client.ActiveStudy;
            Check(copy?.IsControl == true && File.Exists(studyPath), "matching-code-persists-control-assignment");
            copy.arm = "personalized";
            ApplySyntheticParticipantCodeReply(client, surveyCode, copy);
            ApplySyntheticParticipantCodeReply(client, surveyCode, null);
            Check(client.ActiveStudy?.IsControl == true, "conflicting-arm-and-old-server-preserve-study");
            string staleStudy = File.ReadAllText(studyPath);
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            client = PersonalizationClient.Instance;
            Check(client.ParticipantCode == surveyCode && client.ActiveStudy?.IsControl == true,
                "offline-restart-restores-same-survey-code-and-study");
            var staleEnabledQueue = store.Load();
            Check(client.SetConsent(false) && !client.Consented && client.PendingCount == 0 && client.DeletionPending,
                "operator-withdrawal-immediate-local-clear");
            Check(client.ParticipantCode == null && client.ActiveStudy == null,
                "participant-code-hidden-on-pending-withdrawal");
            string deletionQueue=File.ReadAllText(queuePath), deletionEnrollment=File.ReadAllText(enrollment);
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            var blockedReset=PersonalizationClient.ResetLocalDataForAppReset("synthetic-pending-delete");
            Check(blockedReset.status=="PENDING" && blockedReset.errorCode=="SERVER_DELETION_PENDING",
                "local-reset-preserves-pending-server-deletion");
            Check(File.ReadAllText(queuePath)==deletionQueue && File.ReadAllText(enrollment)==deletionEnrollment
                && !File.Exists(Path.Combine(root,"personalization-local-reset")),
                "pending-deletion-credentials-preserved");
            client = PersonalizationClient.Instance;
            Check(client.Configured && !client.Consented && !client.MeasurementConsented && client.DeletionPending,
                "pending-deletion-reload-cannot-reactivate");
            while (client.DeletionPending || !client.EnrollmentRevoked) yield return null;
            Check(!client.Consented && client.PendingCount == 0, "server-deletion-acknowledged");
            Check(client.ParticipantCode == null && client.ActiveStudy == null && !File.Exists(studyPath)
                && !File.Exists(Path.Combine(root, ParticipantCodeStore.FileName)), "participant-code-cache-erased-after-withdrawal");
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            client = PersonalizationClient.Instance;
            yield return new WaitForSecondsRealtime(3.2f);
            Check(client.Configured && client.EnrollmentRevoked && !client.Consented && !client.MeasurementConsented,
                "revoked-enrollment-reload-cannot-reactivate");
            Check(!client.Record("recommendation_shown", Guid.NewGuid().ToString("N"), "course:MBCT2W01",
                new[] { 1f, .5f, .25f, 1f }, "local-rules-v1") && client.PendingCount == 0,
                "revoked-enrollment-cannot-record");
            // Replay a stale copy of the same enrolled client's storage after
            // the real loopback server has revoked it. The fresh client must
            // clear its valid-looking offline code on the authenticated 403.
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            store.Save(staleEnabledQueue);
            ParticipantCodeStore.Save(root, staleEnabledQueue.EnrollmentFingerprint, surveyCode);
            File.WriteAllText(studyPath, staleStudy);
            client = PersonalizationClient.Instance;
            Check(client.ParticipantCode == surveyCode && client.Consented && client.ActiveStudy?.IsControl == true,
                "stale-code-is-visible-before-revalidation");
            retryDeadline = Time.realtimeSinceStartup + 8;
            while (!client.EnrollmentRevoked && Time.realtimeSinceStartup < retryDeadline) yield return null;
            Check(client.EnrollmentRevoked && !client.Consented && !client.MeasurementConsented
                && client.ParticipantCode == null && !File.Exists(Path.Combine(root, ParticipantCodeStore.FileName))
                && client.ActiveStudy == null && !File.Exists(studyPath) && store.Load().EnrollmentRevoked,
                "authenticated-server-revocation-erases-cached-code");
            UnityEngine.Object.DestroyImmediate(client.gameObject);
            client = PersonalizationClient.Instance;
            Check(client.EnrollmentRevoked && !client.Consented && client.ParticipantCode == null,
                "server-revocation-cannot-reactivate-on-relaunch");
            Check(PersonalizationClient.ResetLocalDataForAppReset("synthetic-completed-delete").status=="AVAILABLE"
                && !File.Exists(enrollment) && !File.Exists(queuePath)
                && File.Exists(Path.Combine(root,"personalization-local-reset")),
                "local-reset-finishes-after-server-deletion");
        }
        static void Finish(Exception failure)
        {
            if (finishing) return;
            finishing = true;
            EditorApplication.update -= WaitForPlay;
            EditorApplication.update -= WatchRun;
            SessionState.SetBool(Key, false);
            if (report == null) report = new Report();
            report.status = failure == null ? "PASS" : "FAIL";
            // Assertion names/types suffice; enrollment and request details must
            // not be copied from arbitrary exception messages into the report.
            report.error = failure == null ? null : failure.GetType().Name;
            try { Marker("client-result.json", JsonUtility.ToJson(report, true)); }
            catch (Exception) { EditorApplication.Exit(1); return; }
            Debug.Log("Personalization Play validation: " + report.status + ", checks=" + report.checks.Count);
            EditorApplication.Exit(failure == null ? 0 : 1);
        }
    }
}

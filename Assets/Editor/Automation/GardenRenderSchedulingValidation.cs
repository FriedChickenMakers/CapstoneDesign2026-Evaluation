using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace CapstoneDesign.EditorTools
{
    // Actual Play-mode camera passes, independent of game saves and enrollment.
    [InitializeOnLoad]
    public static class GardenRenderSchedulingValidation
    {
        const string Key = "Capstone.GardenRenderSchedulingValidation";
        static double deadline;
        static GardenRenderSchedulingDriver driver;
        static GardenRenderSchedulingValidation()
        {
            if (SessionState.GetBool(Key, false)) EditorApplication.update += WaitForPlay;
        }
        public static void Start()
        {
            if (!Application.isBatchMode || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CAPSTONE_ARTIFACTS")))
                throw new InvalidOperationException("Explicit batch mode and capture directory required.");
            SessionState.SetBool(Key, true);
            SessionState.SetFloat(Key + ".Deadline", (float)EditorApplication.timeSinceStartup + 90);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorApplication.update -= WaitForPlay;
            EditorApplication.update += WaitForPlay;
            EditorApplication.EnterPlaymode();
        }
        static void WaitForPlay()
        {
            if (EditorApplication.timeSinceStartup > SessionState.GetFloat(Key + ".Deadline", 0))
            { Finish(new GardenRenderSchedulingDriver.Report { error = "Play startup timed out." }); return; }
            if (!EditorApplication.isPlaying) return;
            EditorApplication.update -= WaitForPlay;
            Application.runInBackground = true;
            var owner = new GameObject("Synthetic garden render scheduling driver");
            owner.SetActive(false);
            driver = owner.AddComponent<GardenRenderSchedulingDriver>();
            driver.Finished = Finish;
            deadline = EditorApplication.timeSinceStartup + 30;
            EditorApplication.update += Watch;
            owner.SetActive(true);
        }
        static void Watch()
        {
            if (EditorApplication.timeSinceStartup > deadline)
                Finish(new GardenRenderSchedulingDriver.Report { error = "Runtime frames timed out." });
        }
        static void Finish(GardenRenderSchedulingDriver.Report report)
        {
            EditorApplication.update -= WaitForPlay;
            EditorApplication.update -= Watch;
            SessionState.SetBool(Key, false);
            if (driver != null) driver.enabled = false;
            report.status = string.IsNullOrEmpty(report.error) ? "pass" : "fail";
            string output = Path.Combine(Environment.GetEnvironmentVariable("CAPSTONE_ARTIFACTS"), "garden-render-scheduling");
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, "report.json"), JsonUtility.ToJson(report, true));
            Debug.Log("GARDEN_RENDER_SCHEDULING_" + report.status.ToUpperInvariant() + " checks=" + report.checks.Count + " maxPassesPerFrame=" + report.maxPassesPerFrame);
            EditorApplication.Exit(report.status == "pass" ? 0 : 1);
        }
    }

    [DefaultExecutionOrder(3000)]
    public sealed class GardenRenderSchedulingDriver : MonoBehaviour
    {
        [Serializable] public sealed class FrameResult { public int phase, frame, passes; }
        [Serializable] public sealed class Report
        {
            public string status, error;
            public bool synthetic = true, actualPlayMode = true;
            public int maxPassesPerFrame, maximumRenderDepth;
            public List<string> checks = new List<string>();
            public List<FrameResult> frames = new List<FrameResult>();
        }
        public Action<Report> Finished;
        readonly Report report = new Report();
        readonly Dictionary<int, int> passes = new Dictionary<int, int>();
        Camera camera;
        GardenSkyEnvironment environment;
        PrototypeIslandDrag orbit;
        GameObject visual, surface;
        Canvas canvas;
        RenderTexture target, homeTarget;
        int phase = -1, renderDepth;
        int recoveryStart = -1;
        double orbitSettleDeadline;
        Quaternion lastPresented, expected;
        float previousOrbitTravel;
        bool completed;

        void Start()
        {
            try
            {
                visual = new GameObject("Synthetic render garden");
                var view = new GameObject("Synthetic garden camera");
                view.transform.SetParent(visual.transform, false);
                camera = view.AddComponent<Camera>(); camera.enabled = false;
                camera.orthographic = true; camera.orthographicSize = 3;
                target = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGBHalf);
                camera.targetTexture = target;
                environment = GardenSkyEnvironment.Ensure(camera, visual.transform);
                surface = new GameObject("Synthetic orbit input", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
                orbit = surface.AddComponent<PrototypeIslandDrag>(); orbit.previewCamera = camera;
                RenderPipelineManager.beginCameraRendering += Begin;
                RenderPipelineManager.endCameraRendering += End;
            }
            catch (Exception error) { Fail(error); }
        }
        void Begin(ScriptableRenderContext context, Camera view)
        {
            if (view != camera) return;
            passes.TryGetValue(Time.frameCount, out int count); passes[Time.frameCount] = count + 1;
            report.maximumRenderDepth = Math.Max(report.maximumRenderDepth, ++renderDepth);
            lastPresented = camera.transform.rotation;
        }
        void End(ScriptableRenderContext context, Camera view) { if (view == camera) renderDepth--; }
        int CurrentPasses() => passes.TryGetValue(Time.frameCount, out int count) ? count : 0;
        void Update()
        {
            if (completed || camera == null) return;
            try
            {
                phase++;
                if (phase == 1 || phase == 5)
                {
                    if (phase == 5) environment.enabled = true;
                    int before = CurrentPasses();
                    for (int i = 0; i < 32; i++) orbit.RestoreAngles(new Vector2(i - 16, 30));
                    expected = camera.transform.rotation;
                    Check(CurrentPasses() == before, "Orbit burst queues without synchronous camera passes, phase=" + phase);
                }
                if (phase == 2)
                {
                    camera.Render();
                    Check(CurrentPasses() == 1, "An external camera capture renders immediately once");
                    orbit.RestoreAngles(new Vector2(60, 35)); expected = camera.transform.rotation;
                }
                if (phase == 4)
                {
                    environment.enabled = false;
                    Check(!GardenSkyEnvironment.RequestViewRender(camera), "Disabled environment does not claim a standalone redraw");
                    orbit.ResetView(); expected = camera.transform.rotation;
                    Check(CurrentPasses() == 1, "Standalone orbit/reset retains its immediate fallback");
                }
                if (phase == 6)
                {
                    camera.gameObject.SetActive(false);
                    GardenSkyEnvironment.RequestViewRender(camera);
                }
                if (phase == 7) camera.gameObject.SetActive(true);
                if (phase == 8) BeginSeamDrag();
                if (recoveryStart >= 0) ExerciseRecovery(phase - recoveryStart);
            }
            catch (Exception error) { Fail(error); }
        }
        void LateUpdate()
        {
            if (completed || phase < 0) return;
            try
            {
                int count = CurrentPasses();
                report.frames.Add(new FrameResult { phase = phase, frame = Time.frameCount, passes = count });
                report.maxPassesPerFrame = Math.Max(report.maxPassesPerFrame, count);
                Check(count <= 1 && renderDepth == 0, "No duplicate or recursive garden pass, phase=" + phase);
                if (phase == 1 || phase == 3 || phase == 4 || phase == 5)
                    Check(count == 1 && Quaternion.Angle(lastPresented, expected) < .01f, "Final requested orbit pose is presented, phase=" + phase);
                if (phase == 2) Check(count == 1, "Cloud/orbit request does not duplicate an earlier explicit pass");
                if (phase == 6) Check(count == 0, "Inactive camera stays idle with a pending redraw");
                if (phase == 7)
                    Check(count == 1, "Pending redraw resumes when the camera becomes visible");
                if (recoveryStart >= 0) CheckRecoveryRender(phase - recoveryStart, count);
                else if (phase >= 8) CheckSettlingOrbit(count);
            }
            catch (Exception error) { Fail(error); }
        }

        void BeginSeamDrag()
        {
            orbitSettleDeadline = Time.realtimeSinceStartupAsDouble + 5;
            orbit.SmoothUserOrbit = true;
            orbit.RestoreAngles(new Vector2(170, 15));
            var before = camera.transform.rotation;
            var rect = (RectTransform)surface.transform;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 center = (corners[0] + corners[2]) * .5f;
            var pointer = new PointerEventData(null)
            {
                pointerId = -1, button = PointerEventData.InputButton.Left,
                pressPosition = center, position = center
            };
            orbit.OnBeginDrag(pointer);
            pointer.position += Vector2.right * ((corners[2].x - corners[0].x) / 8);
            orbit.OnDrag(pointer);
            orbit.OnEndDrag(pointer);
            Check(!orbit.IsDragging && Mathf.Abs(Mathf.DeltaAngle(orbit.Angles.x, 215)) < .01f
                && Quaternion.Angle(before, camera.transform.rotation) < .01f,
                "Drag crossing 180 degrees queues its target and release leaves the presented pose intact");
        }

        void CheckSettlingOrbit(int count)
        {
            var pose = camera.transform;
            float travel = Mathf.DeltaAngle(170, pose.eulerAngles.y);
            Check(travel + .01f >= previousOrbitTravel && travel >= -.01f && travel <= 45.01f
                && Mathf.Abs((pose.position - orbit.focus).magnitude - orbit.distance) < .001f,
                "Released orbit settles without reverse motion or radial drift, phase=" + phase);
            previousOrbitTravel = travel;
            if (Mathf.Abs(travel - 45) > .001f)
            {
                if (Time.realtimeSinceStartupAsDouble > orbitSettleDeadline)
                    throw new InvalidOperationException("Released orbit did not settle, travelled " + travel + " degrees.");
                return;
            }
            Check(count == 1 && Mathf.Abs(Mathf.DeltaAngle(lastPresented.eulerAngles.x, 15)) < .01f
                && Mathf.Abs(Mathf.DeltaAngle(lastPresented.eulerAngles.y, 215)) < .01f,
                "Deferred rendering presents the final pointer target after release");
            recoveryStart = phase + 1;
        }

        void ExerciseRecovery(int step)
        {
            switch (step)
            {
                case 0:
                    canvas = new GameObject("Synthetic home canvas", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    var layout = surface.AddComponent<PrototypeGardenPreviewLayout>();
                    layout.orbit = orbit;
                    layout.UseFullScreenBackground(canvas);
                    surface.GetComponent<RawImage>().enabled = false; // Only the garden camera may recreate the released target.
                    environment.PreviewLayout = layout;
                    Canvas.ForceUpdateCanvases();
                    Check(layout.TryPrepareRenderTarget(camera), "Fullscreen garden target is ready before suspension");
                    homeTarget = camera.targetTexture;
                    Check(homeTarget != null && homeTarget != target && homeTarget.IsCreated(),
                        "Preview has allocated its own GPU target");
                    homeTarget.Release();
                    Check(layout.TryPrepareRenderTarget(camera) && camera.targetTexture == homeTarget && homeTarget.IsCreated(),
                        "Lost same-size storage is recreated before any camera pass");
                    camera.targetTexture = target;
                    Check(layout.TryPrepareRenderTarget(camera) && camera.targetTexture == target &&
                        surface.GetComponent<RawImage>().texture == homeTarget,
                        "A temporary capture keeps its own camera target and the home image keeps its texture");
                    camera.targetTexture = homeTarget;
                    break;
                case 1:
                    GardenSkyEnvironment.SetApplicationPaused(true);
                    GardenSkyEnvironment.SetApplicationFocus(false);
                    homeTarget.Release();
                    Check(!homeTarget.IsCreated(), "Simulated display loss releases the native texture");
                    // Test an idle garden whose next cloud tick falls after the
                    // two-frame grace period, independent of this Editor's frame rate.
                    var fields = BindingFlags.Instance | BindingFlags.NonPublic;
                    typeof(GardenSkyEnvironment).GetField("nextRender", fields).SetValue(environment, float.PositiveInfinity);
                    Check(!(bool)typeof(GardenSkyEnvironment).GetField("renderRequested", fields).GetValue(environment),
                        "Idle garden had no input, timer or pending redraw when suspended");
                    break;
                case 2:
                    GardenSkyEnvironment.SetApplicationPaused(false); // Still unfocused.
                    break;
                case 3:
                case 4:
                    GardenSkyEnvironment.SetApplicationFocus(true); // The duplicate must not restart the grace period.
                    break;
                case 6:
                    GardenSkyEnvironment.SetApplicationFocus(false);
                    GardenSkyEnvironment.SetApplicationPaused(true);
                    GardenSkyEnvironment.RequestViewRender(camera);
                    break;
                case 7:
                    GardenSkyEnvironment.SetApplicationFocus(true); // Still paused.
                    break;
                case 8:
                case 9:
                    GardenSkyEnvironment.SetApplicationPaused(false);
                    break;
            }
        }

        void CheckRecoveryRender(int step, int count)
        {
            if ((step >= 1 && step <= 4) || (step >= 6 && step <= 9))
            {
                Check(count == 0, "Garden stays idle until both signals and the recovery delay have cleared, step=" + step);
                if (step <= 4)
                    Check(!homeTarget.IsCreated(), "Lost GPU texture is not recreated during suspension or recovery delay, step=" + step);
            }
            if (step == 5)
            {
                Check(count == 1 && camera.targetTexture == homeTarget && homeTarget.IsCreated(),
                    "First recovered frame recreates the lost target and draws once without input or a cloud tick");
            }
            if (step == 10)
            {
                Check(count == 1, "Focus-before-unpause order also resumes the pending render once");
                completed = true;
                Finished?.Invoke(report);
            }
        }
        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
            report.checks.Add(message);
        }
        void Fail(Exception error)
        {
            if (completed) return;
            completed = true; report.error = error.ToString(); Finished?.Invoke(report);
        }
        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
            if (surface != null) Destroy(surface);
            if (canvas != null) Destroy(canvas.gameObject);
            if (visual != null) Destroy(visual);
            if (target != null) { target.Release(); Destroy(target); }
        }
    }
}

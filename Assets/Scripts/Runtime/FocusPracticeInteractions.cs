using System;
using System.Collections.Generic;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed class FocusPracticeTimeDisplay : MonoBehaviour
    {
        Text elapsedLabel, totalLabel;
        Image progress;
        int shownElapsed = -1, shownTotal = -1;

        public static FocusPracticeTimeDisplay Create(Transform parent, float x, float y, float width, float height, Color ink, Color accent)
        {
            var row = FigmaMissionUi.Rect(parent, "Focus.TimerProgress", x, y, width, height);
            var display = row.gameObject.AddComponent<FocusPracticeTimeDisplay>();
            const float labelWidth = 64, gap = 10, barHeight = 10;
            display.elapsedLabel = FigmaMissionUi.Label(row, "", 0, 0, labelWidth, height, 16, ink, true, TextAnchor.MiddleLeft);
            display.elapsedLabel.name = "Focus.TimerStatus";
            display.totalLabel = FigmaMissionUi.Label(row, "", width - labelWidth, 0, labelWidth, height, 16, ink, true, TextAnchor.MiddleRight);
            display.totalLabel.name = "Focus.TimerTotal";
            display.elapsedLabel.raycastTarget = display.totalLabel.raycastTarget = false;
            var trackColor = accent; trackColor.a = .18f;
            float barWidth = width - 2 * (labelWidth + gap);
            var track = FigmaMissionUi.Box(row, "Focus.TimerTrack", labelWidth + gap, (height - barHeight) / 2, barWidth, barHeight, trackColor, 5);
            display.progress = FigmaMissionUi.Box(track, "Focus.TimerFill", 0, 0, barWidth, barHeight, accent, 5).GetComponent<Image>();
            var fillRect = display.progress.rectTransform;
            fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = fillRect.offsetMax = Vector2.zero;
            display.Show(0, 0, 0);
            return display;
        }

        public void Show(int elapsedSeconds, int totalSeconds, float fraction)
        {
            int elapsed = Mathf.Max(0, elapsedSeconds), total = Mathf.Max(0, totalSeconds);
            if (elapsed != shownElapsed) { shownElapsed = elapsed; elapsedLabel.text = elapsed + "초"; }
            if (total != shownTotal) { shownTotal = total; totalLabel.text = total + "초"; }
            float amount = total > 0 ? Mathf.Clamp01((elapsed + Mathf.Clamp01(fraction)) / total) : 0;
            progress.enabled = amount > 0;
            progress.rectTransform.anchorMax = new Vector2(amount, 1);
        }
    }

    public sealed class FocusPracticeClock:MonoBehaviour
    {
        public FocusPracticeTimeDisplay TimeDisplay;public Button Toggle;public int RecommendedSeconds,ElapsedSeconds;
        public Func<int,bool> Persist;
        public Func<bool> StartPractice;public Action StateChanged;public bool PreviouslyStarted;
        float fraction,sinceSave;bool running,started;
        static readonly HashSet<FocusPracticeClock> awakeClocks = new HashSet<FocusPracticeClock>();
        static int previousSleepTimeout;

        void UpdateScreenAwake()
        {
            if (running && isActiveAndEnabled)
            {
                if (awakeClocks.Count == 0) previousSleepTimeout = Screen.sleepTimeout;
                awakeClocks.Add(this);
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
            }
            else if (awakeClocks.Remove(this) && awakeClocks.Count == 0)
            {
                Screen.sleepTimeout = previousSleepTimeout;
            }
        }

        void OnDisable()
        {
            running = false;
            UpdateScreenAwake();
        }

        public bool Running=>running;public bool HasStarted=>started;
        public void Initialize(){started=PreviouslyStarted||StartPractice==null&&ElapsedSeconds>0;if(Toggle!=null)Toggle.onClick.AddListener(ToggleRunning);Refresh();}
        void Update()
        {
            if(!running)return;fraction+=Time.unscaledDeltaTime;sinceSave+=Time.unscaledDeltaTime;
            if(fraction>=1){int whole=(int)fraction;ElapsedSeconds=Math.Min(86400,ElapsedSeconds+whole);fraction-=whole;Refresh();}
            if(sinceSave>=5){sinceSave=0;if(!Flush()){running=false;Refresh();}}
            RefreshTimeDisplay();
        }
        public void ToggleRunning()
        {
            if(!running && !started && StartPractice!=null && !StartPractice())return;
            running=!running;if(!Flush())running=false;else if(running)started=true;Refresh();
        }
        public bool Flush()=>Persist==null||Persist(ElapsedSeconds);
        public void Pause(){running=false;Flush();Refresh();}
        void OnApplicationPause(bool pause){if(pause)Pause();}
        void OnApplicationFocus(bool focused){if(!focused)Pause();}
        void Refresh()
        {
            UpdateScreenAwake();
            RefreshTimeDisplay();
            StateChanged?.Invoke();
            if(Toggle!=null){var label=Toggle.GetComponentInChildren<Text>();if(label!=null)label.text=running?"일시정지":started?"이어하기":"시작하기";}
        }
        void RefreshTimeDisplay(){if(TimeDisplay!=null)TimeDisplay.Show(ElapsedSeconds,RecommendedSeconds,fraction);}
    }
    public sealed class FocusBreathingPulse:MonoBehaviour
    {
        Vector3 scale;float elapsed;
        void Awake(){FigmaMissionUi.CenterPivot(transform as RectTransform);scale=transform.localScale;}
        void Update(){if(FigmaMissionUi.ReducedMotion){transform.localScale=scale;return;}elapsed+=Time.unscaledDeltaTime;transform.localScale=scale*(1+Mathf.Sin(elapsed*Mathf.PI/4)*.04f);}
    }
    public sealed class FocusWalkingProgressView : MonoBehaviour
    {
        Text count, goal, status;
        RectTransform bar;
        Image fill;
        public Action RefreshReading;
        float nextRefresh;

        public static FocusWalkingProgressView Create(Transform parent, float width, Color ink, Color accent)
        {
            var root = FigmaMissionUi.Rect(parent, "Focus.WalkingProgress", 0, 0, width, 76);
            var view = root.gameObject.AddComponent<FocusWalkingProgressView>();
            view.bar = FigmaMissionUi.Rect(root, "Focus.WalkingBar", 0, 0, width, 47);
            view.count = FigmaMissionUi.Label(view.bar, "", 0, 0, width / 2, 28, 16, ink, true, TextAnchor.MiddleLeft);
            view.count.name = "Focus.WalkingCount";
            view.goal = FigmaMissionUi.Label(view.bar, "", width / 2, 0, width / 2, 28, 16, ink, true, TextAnchor.MiddleRight);
            view.goal.name = "Focus.WalkingGoal";
            var trackColor = accent;
            trackColor.a = .18f;
            var track = FigmaMissionUi.Box(view.bar, "Focus.WalkingTrack", 0, 32, width, 10, trackColor, 5);
            view.fill = FigmaMissionUi.Box(track, "Focus.WalkingFill", 0, 0, width, 10, accent, 5).GetComponent<Image>();
            view.fill.rectTransform.anchorMin = Vector2.zero;
            view.fill.rectTransform.anchorMax = Vector2.one;
            view.fill.rectTransform.offsetMin = view.fill.rectTransform.offsetMax = Vector2.zero;
            view.status = FigmaMissionUi.Label(root, "", 0, 46, width, 25, 14, ink, false, TextAnchor.MiddleCenter);
            view.status.name = "Focus.WalkingStatus";
            return view;
        }

        public void Show(int steps, int target, bool measured, bool showBar, string message)
        {
            bar.gameObject.SetActive(showBar);
            count.text = (measured ? steps.ToString("N0") : "—") + "걸음";
            goal.text = target > 0 ? "목표 " + target.ToString("N0") + "걸음" : "";
            float amount = measured && target > 0 ? Mathf.Clamp01((float)steps / target) : 0;
            fill.enabled = amount > 0;
            fill.rectTransform.anchorMax = new Vector2(amount, 1);
            status.text = message;
            status.rectTransform.anchoredPosition = new Vector2(0, showBar ? -46 : 0);
            status.gameObject.SetActive(!string.IsNullOrEmpty(message));
        }

        public void Refresh() => RefreshReading?.Invoke();

        void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + .25f;
            Refresh();
        }
    }
    [RequireComponent(typeof(RectTransform),typeof(CanvasRenderer))]
    public sealed class FocusDrawingSurface:MaskableGraphic,IPointerDownHandler,IDragHandler,IPointerUpHandler
    {
        public bool ReadOnly;
        public Func<bool> CanInteract;
        public Action<string> Changed;
        public Action StrokeEnded;
        List<List<FocusDrawingPoint>> strokes=new List<List<FocusDrawingPoint>>();
        readonly List<string> undo=new List<string>();
        bool drawing;
        public string Value=>FocusDrawingData.Encode(strokes);
        public void Load(string value){strokes=FocusDrawingData.Decode(value);undo.Clear();SetVerticesDirty();}
        void Remember(){if(undo.Count>=64)undo.RemoveAt(0);undo.Add(Value);}
        public void Clear(){if(ReadOnly||CanInteract!=null&&!CanInteract()||strokes.Count==0)return;Remember();strokes.Clear();drawing=false;Notify();StrokeEnded?.Invoke();}
        public void Undo()
        {
            if(ReadOnly||CanInteract!=null&&!CanInteract())return;
            if(undo.Count>0){strokes=FocusDrawingData.Decode(undo[undo.Count-1]);undo.RemoveAt(undo.Count-1);}
            else if(strokes.Count>0)strokes.RemoveAt(strokes.Count-1);
            else return;
            drawing=false;Notify();StrokeEnded?.Invoke();
        }
        public void OnPointerDown(PointerEventData data)
        {
            if(ReadOnly||CanInteract!=null&&!CanInteract()||data.button!=PointerEventData.InputButton.Left||strokes.Count>=FocusDrawingData.MaximumStrokes)return;
            Remember();strokes.Add(new List<FocusDrawingPoint>());drawing=true;Add(data);
        }
        public void OnDrag(PointerEventData data){if(drawing&&(CanInteract==null||CanInteract()))Add(data);}
        public void OnPointerUp(PointerEventData data){if(!drawing)return;drawing=false;if(CanInteract==null||CanInteract())StrokeEnded?.Invoke();}
        void Add(PointerEventData data)
        {
            if(strokes.Sum(s=>s.Count)>=FocusDrawingData.MaximumPoints)return;
            Vector2 point;if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,data.position,data.pressEventCamera,out point))return;
            var rect=rectTransform.rect;var value=new FocusDrawingPoint(Mathf.RoundToInt((point.x-rect.xMin)/rect.width*63),Mathf.RoundToInt((point.y-rect.yMin)/rect.height*63));
            var last=strokes[strokes.Count-1];if(last.Count>0&&last[last.Count-1].X==value.X&&last[last.Count-1].Y==value.Y)return;
            last.Add(value);Notify();
        }
        void Notify(){SetVerticesDirty();Changed?.Invoke(Value);}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var rect=rectTransform.rect;
            foreach(var stroke in strokes)
            {
                if(stroke.Count==1){var point=Point(stroke[0],rect);Quad(mesh,point+new Vector2(-1.7f,-1.7f),point+new Vector2(1.7f,-1.7f),point+new Vector2(1.7f,1.7f),point+new Vector2(-1.7f,1.7f));}
                for(int i=1;i<stroke.Count;i++){var a=Point(stroke[i-1],rect);var b=Point(stroke[i],rect);var delta=b-a;if(delta.sqrMagnitude<.001f)continue;var normal=new Vector2(-delta.y,delta.x).normalized*1.7f;Quad(mesh,a-normal,b-normal,b+normal,a+normal);}
            }
        }
        static Vector2 Point(FocusDrawingPoint point,Rect rect)=>new Vector2(rect.xMin+point.X/63f*rect.width,rect.yMin+point.Y/63f*rect.height);
        void Quad(VertexHelper mesh,Vector2 a,Vector2 b,Vector2 c,Vector2 d){int n=mesh.currentVertCount;mesh.AddVert(a,color,Vector2.zero);mesh.AddVert(b,color,Vector2.zero);mesh.AddVert(c,color,Vector2.zero);mesh.AddVert(d,color,Vector2.zero);mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);}
    }
    public sealed class FocusAudioPlayer:MonoBehaviour
    {
        public AudioSource Source;public Text Status,Duration;public Image Progress;public Button Toggle,Replay;public string Transcript;
        bool paused,started,wasPlaying,resumeStoredPosition;float nextRefresh,storedPosition;
        public bool HasStarted=>started;
        public Func<bool> StartPractice;
        public bool Playing=>Source!=null&&Source.isPlaying;
        public void ResumePlayback(){if(paused&&Source!=null&&Source.clip!=null)TogglePlayback();}
        public float PlaybackPosition=>resumeStoredPosition?storedPosition:Source==null?0:Source.time;
        // Used by the basic-mission reading slides; existing players keep their default lifecycle.
        public void PausePlayback(){if(Source!=null&&Source.isPlaying){Source.Pause();paused=true;}Refresh();}
        public void RestorePaused(float position)
        {
            if(Source==null||Source.clip==null)return;
            // A replacement source has no paused voice yet. Retain the seek until
            // Play creates one; setting time on a stopped source can reset to zero.
            storedPosition=Mathf.Clamp(position,0,Mathf.Max(0,Source.clip.length-.01f));
            started=true;paused=true;resumeStoredPosition=true;Refresh();
        }
        public void Initialize()
        {
            if(Toggle!=null)Toggle.onClick.AddListener(TogglePlayback);
            if(Replay!=null)Replay.onClick.AddListener(()=>{if(Source==null||Source.clip==null||StartPractice!=null&&!StartPractice())return;Source.Stop();Source.Play();paused=false;resumeStoredPosition=false;started=true;Refresh();});Refresh();
        }
        void TogglePlayback()
        {
            if(Source==null||Source.clip==null)return;
            if(Source.isPlaying){Source.Pause();paused=true;}
            else
            {
                if(StartPractice!=null&&!StartPractice())return;
                if(paused&&!resumeStoredPosition)Source.UnPause();
                else {Source.Play();if(resumeStoredPosition)Source.time=storedPosition;}
                paused=false;resumeStoredPosition=false;started=true;
            }
            Refresh();
        }
        void Update(){if(Time.unscaledTime<nextRefresh)return;nextRefresh=Time.unscaledTime+.15f;Refresh();}
        void OnApplicationPause(bool pause){if(pause&&Source!=null&&Source.isPlaying){Source.Pause();paused=true;Refresh();}}
        void OnApplicationFocus(bool focused){if(!focused&&Source!=null&&Source.isPlaying){Source.Pause();paused=true;Refresh();}}
        void Refresh()
        {
            bool available=Source!=null&&Source.clip!=null,playing=available&&Source.isPlaying;
            bool finished=available&&started&&!playing&&!paused&&(wasPlaying||Source.time<=.01f);
            float total=available?Source.clip.length:0,elapsed=available?(finished?total:PlaybackPosition):0;
            if(Status!=null)Status.text=!available?"음성 대신 아래에서 글을 읽어주세요.":playing?"이야기를 듣고 있어요":paused?"잠시 멈췄어요":finished?"이야기를 모두 들었어요":"재생 버튼을 눌러 들어보세요";
            if(Duration!=null)Duration.text=available?Format(elapsed)+" / "+Format(total):"";
            if(Progress!=null)Progress.rectTransform.sizeDelta=new Vector2(total>0?268*Mathf.Clamp01(elapsed/total):0,4);
            if(Toggle!=null){Toggle.interactable=available;var t=Toggle.GetComponentInChildren<Text>();if(t!=null)t.text=playing?"일시정지":paused?"계속 듣기":finished?"다시 듣기":"이야기 듣기";}
            if(Replay!=null)Replay.interactable=available;wasPlaying=playing;
        }
        static string Format(float seconds){int value=Mathf.FloorToInt(seconds);return value/60+":"+(value%60).ToString("00");}
    }
}

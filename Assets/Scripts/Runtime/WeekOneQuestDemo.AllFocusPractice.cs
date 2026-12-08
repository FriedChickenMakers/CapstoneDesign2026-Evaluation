using System;
using System.Linq;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        FocusPracticeClock focusPracticeClock;
        FocusDrawingSurface focusDrawing;
        string focusInteractionSession;
        int focusInteractionStep=-1;

        bool SaveFocusActivity()
        {
            if(!opened||screen!="focus-practice"||focusInteractionSession!=sessionId)return true;
            var active=ActiveSession();
            if(active==null||active.InstructionStep!=focusInteractionStep||active.Status==ParticipationState.Selected||active.Status==ParticipationState.RewardCommitted||active.Status==ParticipationState.Ended)return true;
            if(focusPlanPersist!=null&&!focusPlanPersist())return false;
            if(focusDrawing!=null){focusAnswer=focusDrawing.Value;focusDirty=true;}
            if(UsesBasicFocusSlides(active))return SaveBasicFocusActivity(active);
            return focusPracticeClock==null||focusPracticeClock.Flush();
        }
        void AttachAllFocusClock(Transform root,FocusMissionDefinition mission,int step)
        {
            focusInteractionSession=sessionId;focusInteractionStep=step;
            if(mission.Code!="M11"||step!=0)focusDrawing=null;
            if(step>=0 && IsFocusWalkingStep(ActiveSession(),mission.Steps[step]))return;
            focusPracticeClock=null;
            if(step<0||mission.Steps[step].RecommendedSeconds<=0)return;
            var session=ActiveSession();string id=session.SessionId;int index=step;
            var selection=FigmaMissionUi.Find<Text>(root,"Focus.SelectionHelp");
            if(selection!=null)selection.rectTransform.anchoredPosition=new Vector2(45,-566);
            var timeDisplay=FocusPracticeTimeDisplay.Create(root,45,610,300,32,FocusMuted(mission),FocusAccent(mission));
            var toggle=FigmaMissionUi.Button(root,"집중 시작",45,650,300,56,()=>{},FocusAccent(mission),Color.white,18);
            toggle.name="Focus.TimerToggle";
            focusPracticeClock=root.gameObject.AddComponent<FocusPracticeClock>();focusPracticeClock.TimeDisplay=timeDisplay;focusPracticeClock.Toggle=toggle;
            var finish=FigmaMissionUi.Find<Button>(root,"Focus.Action");
            if(finish!=null)
            {
                var rect=(RectTransform)finish.transform;FigmaMissionUi.SetRect(rect,45,714,146,48);
                finish.targetGraphic.color=Color.clear;
                var text=finish.GetComponentInChildren<Text>();text.text="실습 마치기";text.color=FocusAccent(mission);text.fontSize=16;text.rectTransform.sizeDelta=new Vector2(130,48);
            }
            focusPracticeClock.ElapsedSeconds=session.FocusStepRecords[step].ElapsedSeconds;
            focusPracticeClock.Persist=elapsed=>FocusSaved(Service.SaveFocusElapsed(id,index,elapsed));
            var shorten=FigmaMissionUi.Button(root,"너무 길어요",199,714,146,48,()=>ShowFocusShortenPrompt(root,mission,id,index),FigmaMissionUi.Warm,FigmaMissionUi.Brown,15);
            shorten.name="Focus.TooLong";BindFocusAdjustmentClock(root,mission,id,index,shorten);
            focusPracticeClock.Initialize();
        }
        void BuildAllFocusPractice(Transform root,FocusMissionDefinition mission,int step,Action next)
        {
            focusDrawing=null;var accent=FocusAccent(mission);var instruction=step<0?null:mission.Steps[step];string kind=instruction?.Kind??"overview";bool walkingReady=true;
            bool walking=instruction!=null&&IsFocusWalkingStep(ActiveSession(),instruction);
            if(walking)focusPracticeClock=null;
            var circle=FigmaMissionUi.Hex(mission.CircleHex??"E1EBE4");
            if(kind=="overview")
            {
                FocusCircle(root,69,291,252,circle);AllFocusIcon(root,mission,103,325,184);
                FocusCaption(root,"한 번에 한 단계씩",accent,563);
            }
            else if(kind=="plan") BuildFocusPlan(root,mission);
            else if(kind=="draw") BuildFocusDrawing(root,mission);
            else if(kind=="review") BuildFocusReview(root,mission,step);
            else if(kind=="choice"||kind=="input"||(kind=="focus"&&instruction.Options.Length>0))
            {
                float size=kind=="input"?84:144;AllFocusIcon(root,mission,(390-size)/2,kind=="input"?241:255,size);
                BuildAllFocusOptions(root,mission,instruction,kind=="input"?332:432);
                if(kind=="input")
                {
                    float labelY=instruction.Options.Length>0?340+Mathf.CeilToInt(instruction.Options.Length/2f)*56:340;
                    FigmaMissionUi.Label(root,instruction.Title+" · "+(instruction.RequiredAnswer?"필수":"선택"),45,labelY,300,28,16,FocusInk(mission),true);
                    focusAnswerInput=FigmaMissionUi.Input(root,instruction.InputHint??"짧게 적어주세요",45,labelY+36,300,92,500);
                    focusAnswerInput.name="Focus.AnswerInput";focusAnswerInput.SetTextWithoutNotify(focusAnswer);
                    var helper=FigmaMissionUi.Label(root,instruction.RequiredAnswer?"한 단어 이상 적거나 위에서 골라주세요.":"적지 않아도 계속할 수 있어요.",45,labelY+136,300,42,14,FocusMuted(mission));helper.name="Focus.InputHelp";
                    focusAnswerInput.onValueChanged.AddListener(value=>{focusAnswer=value;focusDirty=true;RefreshAllFocusOptions(root,mission,instruction);if(!string.IsNullOrWhiteSpace(value))MarkFocusPracticeStarted();var action=FigmaMissionUi.Find<Button>(root,"Focus.Action");if(action!=null&&instruction.RequiredAnswer)action.interactable=!string.IsNullOrWhiteSpace(value);if(instruction.RequiredAnswer)helper.text=string.IsNullOrWhiteSpace(value)?(instruction.Options.Length>0?"한 단어 이상 적거나 위에서 골라주세요.":"완료하려면 한 단어 이상 적어주세요."):"입력했어요. 계속할 수 있어요.";});
                    if(instruction.RequiredAnswer&&instruction.Options.Length==0)helper.text=string.IsNullOrWhiteSpace(focusAnswer)?"완료하려면 한 단어 이상 적어주세요.":"입력했어요. 계속할 수 있어요.";
                    focusAnswerInput.onEndEdit.AddListener(value=>SaveFocusDraft());AttachFocusKeyboard(root,focusAnswerInput,instruction.Title,FigmaMissionUi.Hex(mission.BackgroundHex),accent);
                }
                else FigmaMissionUi.Label(root,string.IsNullOrEmpty(focusAnswer)?(instruction.RequiredAnswer?"한 가지를 선택해 주세요.":"선택 없이도 계속할 수 있어요."):"선택 · "+focusAnswer,45,603,300,30,14,FocusMuted(mission),false,TextAnchor.MiddleCenter).name="Focus.SelectionHelp";
            }
            else if(walking) walkingReady=BuildAllFocusWalking((RectTransform)root,mission,step);
            else if(kind=="listen") BuildAllFocusListening(root,mission);
            else if(kind=="wait")
            {
                AllFocusIcon(root,mission,123,273,144);AllFocusContext(root,mission,"선택한 생활 계기와 실습을 저장했어요.\n돌아오면 여기서 이어갈 수 있어요.",448,112);
                FigmaMissionUi.Button(root,"나중에 이어하기",45,583,300,48,CloseFocusPractice,Color.white,accent,15).name="Focus.ContinueLater";
            }
            else if(kind=="prepare")
            {
                AllFocusIcon(root,mission,123,273,144);AllFocusContext(root,mission,"준비를 마친 뒤\n아래 버튼을 눌러요.",448,112);
            }
            else
            {
                var circleNode=FigmaMissionUi.Rect(root,"집중 아이콘",69,302,252,252);FocusCircle(circleNode,0,0,252,circle);AllFocusIcon(circleNode,mission,34,34,184);
                if(kind=="breathe")circleNode.gameObject.AddComponent<FocusBreathingPulse>();
                string cue=kind=="breathe"?"숨은 내 속도로 · 억지로 바꾸지 않아요":kind=="confirm"?"해본 순서를 돌아보고 마쳐요":"주의가 벗어나면 부드럽게 돌아와요";
                FigmaMissionUi.Label(root,cue,45,instruction.RecommendedSeconds>0?560:570,300,42,14,FocusMuted(mission),false,TextAnchor.MiddleCenter);
                if(instruction.Options.Length>0)BuildAllFocusOptions(root,mission,instruction,586);
            }
            var mainAction=FigmaMissionUi.Button(root,step<0?"시작":kind=="listen"?"듣기 마치기":instruction.ActionLabel,45,650,300,56,next,kind=="listen"?Color.clear:accent,kind=="listen"?accent:Color.white,18);mainAction.name="Focus.Action";
            if(kind=="draw")mainAction.interactable=FocusDrawingData.Decode(focusAnswer).Count>0;
            if(walking)mainAction.interactable=walkingReady;
            if(instruction?.RequiredAnswer==true)mainAction.interactable=!string.IsNullOrWhiteSpace(focusAnswer);
            if(step>=0&&!instruction.RequiredAnswer&&(kind=="input"||kind=="choice"))
                FigmaMissionUi.Button(root,"건너뛰기",125,714,140,48,()=>{focusAnswer="";if(focusAnswerInput!=null)focusAnswerInput.SetTextWithoutNotify("");focusDirty=true;next();},Color.clear,accent,14).name="Focus.Skip";
        }
        static void AllFocusIcon(Transform root,FocusMissionDefinition mission,float x,float y,float size)
            =>FigmaMissionUi.Asset(root,mission.IconAsset,x,y,size,size);
        static void AllFocusContext(Transform root,FocusMissionDefinition mission,string text,float y,float height)
        {
            var card=FigmaMissionUi.Box(root,"현재 행동 안내",45,y,300,height,FocusAlpha(Color.white,.78f),20);
            FigmaMissionUi.Label(card,text,20,24,260,height-36,17,FocusAccent(mission),true,TextAnchor.MiddleCenter);
        }
        void BuildAllFocusOptions(Transform root,FocusMissionDefinition mission,FocusMissionStep step,float y)
        {
            for(int i=0;i<step.Options.Length;i++)
            {
                string option=step.Options[i];bool selected=focusAnswer==option;var accent=FocusAccent(mission);
                var button=FigmaMissionUi.Button(root,option,45+(i%2)*154,y+(i/2)*56,146,48,()=>
                {
                    bool resumeClock=focusPracticeClock!=null&&focusPracticeClock.Running;
                    focusAnswer=focusAnswer==option?"":option;if(focusAnswerInput!=null)focusAnswerInput.SetTextWithoutNotify(focusAnswer);focusDirty=true;
                    if(SaveFocusDraft()){if(!string.IsNullOrEmpty(focusAnswer))MarkFocusPracticeStarted();ShowFocusPractice();if(resumeClock&&focusPracticeClock!=null)focusPracticeClock.ToggleRunning();}
                },selected?accent:FocusAlpha(Color.white,.82f),selected?Color.white:accent,14);button.name="Focus.Option."+option;
            }
        }
        void RefreshAllFocusOptions(Transform root,FocusMissionDefinition mission,FocusMissionStep step)
        {
            var accent=FocusAccent(mission);
            foreach(string option in step.Options)
            {
                var button=FigmaMissionUi.Find<Button>(root,"Focus.Option."+option);
                if(button==null)continue;
                bool selected=focusAnswer==option;
                button.GetComponent<Image>().color=selected?accent:FocusAlpha(Color.white,.82f);
                foreach(var label in button.GetComponentsInChildren<Text>(true))
                    if(label.transform.parent==button.transform)label.color=selected?Color.white:accent;
            }
        }
        void BuildFocusDrawing(Transform root,FocusMissionDefinition mission)
        {
            var card=FigmaMissionUi.Box(root,"낙서 캔버스",45,288,300,256,Color.white,16);card.GetComponent<Image>().raycastTarget=true;
            var drawingRect=FigmaMissionUi.Rect(card,"그리기",8,8,284,240);drawingRect.gameObject.AddComponent<CanvasRenderer>();focusDrawing=drawingRect.gameObject.AddComponent<FocusDrawingSurface>();focusDrawing.color=FocusAccent(mission);focusDrawing.Load(focusAnswer);
            focusDrawing.Changed=value=>{focusAnswer=value;focusDirty=true;var action=FigmaMissionUi.Find<Button>(root,"Focus.Action");if(action!=null)action.interactable=FocusDrawingData.Decode(value).Count>0;};focusDrawing.StrokeEnded=()=>{if(FocusDrawingData.Decode(focusAnswer).Count>0)MarkFocusPracticeStarted();SaveFocusDraft();};
            FigmaMissionUi.Button(root,"되돌리기",45,558,146,48,()=>focusDrawing.Undo(),Color.white,FocusAccent(mission),14).name="Focus.DrawingUndo";
            FigmaMissionUi.Button(root,"모두 지우기",199,558,146,48,()=>focusDrawing.Clear(),Color.clear,FigmaMissionUi.Hex("923E30"),14).name="Focus.DrawingClear";
            FigmaMissionUi.Label(root,"모두 지워도 되돌리기로 복원할 수 있어요.",45,614,300,28,14,FocusMuted(mission),false,TextAnchor.MiddleCenter);
        }
        void BuildFocusReview(Transform root,FocusMissionDefinition mission,int step)
        {
            var records=ActiveSession().FocusStepRecords.Take(step).Where(r=>!r.Skipped&&!string.IsNullOrEmpty(r.Value)).ToArray();
            var box=FigmaMissionUi.Box(root,"저장할 내용 확인",45,295,300,300,Color.white,22);
            if(mission.Code=="M11")
            {
                var drawingRect=FigmaMissionUi.Rect(box,"저장할 그림",8,8,284,234);drawingRect.gameObject.AddComponent<CanvasRenderer>();var drawing=drawingRect.gameObject.AddComponent<FocusDrawingSurface>();drawing.ReadOnly=true;drawing.raycastTarget=false;drawing.color=FocusAccent(mission);drawing.Load(records.FirstOrDefault()?.Value);
                FigmaMissionUi.Label(box,"이전 단계에서 더 그릴 수 있어요.",16,254,268,30,13,FocusMuted(mission),false,TextAnchor.MiddleCenter);return;
            }
            var viewport=FigmaMissionUi.Rect(box,"내용 스크롤",16,16,268,268);viewport.gameObject.AddComponent<RectMask2D>();var maskImage=viewport.gameObject.AddComponent<Image>();maskImage.color=Color.clear;
            var content=FigmaMissionUi.Rect(viewport,"확인 내용",0,0,268,268);float y=0;
            if(records.Length==0){FigmaMissionUi.Label(content,"입력하지 않은 항목은\n건너뛴 것으로 기록해요.",0,30,268,110,17,FocusMuted(mission),false,TextAnchor.MiddleCenter);y=160;}
            foreach(var record in records)
            {
                FigmaMissionUi.Label(content,record.Title,0,y,268,24,13,FocusMuted(mission));y+=30;
                var text=FigmaMissionUi.Label(content,record.Value,0,y,268,50,17,FocusInk(mission),true);float h=Mathf.Max(48,text.preferredHeight);text.rectTransform.sizeDelta=new Vector2(268,h);y+=h+20;
            }
            content.sizeDelta=new Vector2(268,Mathf.Max(268,y));var scroll=viewport.gameObject.AddComponent<ScrollRect>();scroll.content=content;scroll.viewport=viewport;scroll.horizontal=false;scroll.movementType=ScrollRect.MovementType.Clamped;
        }
        bool BuildAllFocusWalking(RectTransform root,FocusMissionDefinition mission,int step)
        {
            AllFocusIcon(root,mission,139,244,112);
            var card=FigmaMissionUi.Box(root,"걸음 진행도",45,370,300,190,Color.white,22);
            var content=FigmaMissionUi.Rect(card,"Focus.WalkingControls",20,12,260,166);
            var session=ActiveSession();
            bool ready=EnsureWalkingGoal(session);
            BuildWalkingControls(root,content,mission,session,step,260,ready,()=>
                root!=null && view==root.gameObject && root.gameObject.activeInHierarchy
                && isActiveAndEnabled && sessionId==session.SessionId && screen=="focus-practice"
                && focusAdjustmentCancel==null);
            return ready;
        }
        void BuildAllFocusListening(Transform root,FocusMissionDefinition mission)
        {
            AllFocusIcon(root,mission,143,245,104);string route=ActiveSession().FocusStepRecords.FirstOrDefault(r=>r.Key=="route")?.Value;
            if(route=="상대의 이야기")
            {AllFocusContext(root,mission,"상대가 말하는 동안\n답을 준비하지 말고 들어요.",418,150);return;}
            var card=FigmaMissionUi.Box(root,"짧은 이야기 음성",45,366,300,260,Color.white,22);
            var player=card.gameObject.AddComponent<FocusAudioPlayer>();player.Source=card.gameObject.AddComponent<AudioSource>();player.StartPractice=MarkFocusPracticeStarted;player.Source.playOnAwake=false;player.Source.clip=Resources.Load<AudioClip>("FocusMissions/Audio/P24-story");
            FigmaMissionUi.Label(card,"창가의 작은 화분",16,16,268,28,18,FocusInk(mission),true);
            player.Status=FigmaMissionUi.Label(card,"",16,52,268,32,14,FocusMuted(mission));
            FigmaMissionUi.Box(card,"음성 재생 구간",16,92,268,4,FigmaMissionUi.Hex(mission.CircleHex));
            player.Progress=FigmaMissionUi.Box(card,"음성 재생 위치",16,92,0,4,FocusAccent(mission)).GetComponent<Image>();
            player.Duration=FigmaMissionUi.Label(card,"",16,104,268,24,14,FocusMuted(mission),false,TextAnchor.MiddleRight);
            player.Toggle=FigmaMissionUi.Button(card,"이야기 듣기",16,140,164,48,()=>{},FocusAccent(mission),Color.white,16);player.Toggle.name="Focus.AudioToggle";
            player.Replay=FigmaMissionUi.Button(card,"다시 듣기",188,140,96,48,()=>{},FigmaMissionUi.Hex(mission.BackgroundHex),FocusAccent(mission),14);player.Replay.name="Focus.AudioReplay";
            FigmaMissionUi.Button(card,"이야기 글 보기",16,196,268,48,()=>ShowFocusStoryTranscript(mission),Color.clear,FocusAccent(mission),14).name="Focus.AudioTranscript";player.Initialize();
        }
        void ShowFocusStoryTranscript(FocusMissionDefinition mission)
        {
            if(!SaveFocusDraft()||!MarkFocusPracticeStarted())return;var root=BeginFigmaPage("focus-story",()=>ShowFocusStoryTranscript(mission),FigmaMissionUi.Hex(mission.BackgroundHex));
            FigmaHeader(root,"창가의 작은 화분","P24 · 앱이 제공하는 짧은 이야기");var body=FigmaScroll(root,180,450,560);
            FigmaMissionUi.Label(body,FocusMissionCatalog.StoryText,32,16,326,500,21,FocusInk(mission));
            FigmaMissionUi.Button(root,"듣기 화면으로",45,698,300,56,ShowFocusPractice,FocusAccent(mission)).name="Focus.CloseTranscript";
        }
    }
}

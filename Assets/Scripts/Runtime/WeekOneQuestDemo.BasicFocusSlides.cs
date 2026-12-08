using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using CapstoneDesign.Runtime.LocalState;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        string basicSlideSession;
        int basicSlideStep = -2, basicSlideRevision, basicElapsed, basicHelpPage = -1, basicTranscriptPage = -1, basicReviewPage;
        bool basicOverview, basicResumeClock, basicAudioStarted;
        float basicAudioPosition;
        FocusAudioPlayer basicAudio;

        static bool UsesBasicFocusSlides(ActivitySession session)
        {
            var mission = FocusMissionCatalog.FindForSession(session);
            return session != null && (session.FocusVersion == FocusMissionCatalog.Version || session.FocusVersion == FocusMissionCatalog.GuidedVersion) && mission != null
                && (FocusAdditionalSlideContent.Supports(mission.Code)
                    || mission.Role == FocusMissionCatalog.BasicRole && int.TryParse(mission.Code.Substring(1), out int code)
                    && code >= 8 && code <= 28);
        }

        void ResetBasicFocusSlides()
        {
            basicSlideSession = null; basicSlideStep = -2; basicSlideRevision++;
            basicElapsed = 0; basicHelpPage = basicTranscriptPage = -1; basicReviewPage = 0;
            basicOverview = basicResumeClock = basicAudioStarted = false;
            basicAudioPosition = 0; basicAudio = null;
            ResetAdditionalSlidePresentation();
        }

        void CaptureBasicFocusActivity()
        {
            if (focusInteractionSession != basicSlideSession || focusInteractionStep != basicSlideStep) return;
            if (focusPracticeClock != null)
            {
                basicElapsed = Math.Max(basicElapsed, focusPracticeClock.ElapsedSeconds);
                basicResumeClock = focusPracticeClock.Running;
            }
            if (basicAudio != null && basicAudio.Source != null)
            {
                basicAudioPosition = basicAudio.PlaybackPosition;
                basicAudioStarted = basicAudio.HasStarted;
            }
        }

        void BindBasicFocusSlides(ActivitySession session)
        {
            CaptureBasicFocusActivity();
            if (basicSlideSession == session.SessionId && basicSlideStep == session.InstructionStep) return;
            ResetBasicFocusSlides();
            basicSlideSession = session.SessionId; basicSlideStep = session.InstructionStep;
            basicOverview = session.Status == ParticipationState.Selected;
            if (basicSlideStep >= 0 && basicSlideStep < session.FocusStepRecords.Count)
                basicElapsed = session.FocusStepRecords[basicSlideStep].ElapsedSeconds;
        }

        bool SaveBasicFocusActivity(ActivitySession session)
        {
            if (basicSlideSession != session.SessionId || basicSlideStep != session.InstructionStep
                || session.Status == ParticipationState.Selected || basicSlideStep < 0
                || basicSlideStep >= session.FocusStepRecords.Count) return true;
            CaptureBasicFocusActivity();
            if (basicElapsed <= session.FocusStepRecords[basicSlideStep].ElapsedSeconds) return true;
            return FocusSaved(Service.SaveFocusElapsed(session.SessionId, basicSlideStep, basicElapsed));
        }

        void PauseBasicFocusActivity()
        {
            CaptureBasicFocusActivity();
            if (focusPracticeClock != null) focusPracticeClock.Pause();
            if (basicAudio != null) basicAudio.PausePlayback();
            basicResumeClock = false;
        }

        static string[] BasicTranscriptPages()
        {
            // Keep the complete existing story, with short reading slides instead of a text wall.
            var pages = new List<string>(); string page = "";
            foreach (string word in FocusMissionCatalog.StoryText.Split(' '))
            {
                if (page.Length > 0 && page.Length + word.Length + 1 > 48) { pages.Add(page); page = ""; }
                page += (page.Length > 0 ? " " : "") + word;
            }
            if (page.Length > 0) pages.Add(page);
            return pages.ToArray();
        }

        FocusStepRecord[] BasicReviewRecords(ActivitySession session, int step) => session.FocusStepRecords.Take(step)
            .Where(record => !record.Skipped && !string.IsNullOrEmpty(record.Value)).ToArray();

        string BasicFocusChoice(FocusMissionDefinition mission, ActivitySession session, int step)
        {
            if (FocusAdditionalSlideContent.Supports(mission.Code))
                return mission.Code == "M13" && step > 0
                    ? session.FocusStepRecords.FirstOrDefault(r => r.Key == "recall")?.Value ?? "" : focusAnswer;
            if (step >= 0 && !string.IsNullOrEmpty(focusAnswer))
            {
                string currentKey = mission.Steps[step].Key;
                // Reflection answers describe the result, not a different practice.
                // Keep the chosen route visible while typing or retrying a save.
                bool selectsPractice = currentKey == "activity" || currentKey == "route" || currentKey == "experience"
                    || mission.Code == "P18" && currentKey == "practice"
                    || mission.Code == "P26" && currentKey == "help"
                    || mission.Code == "P27" && currentKey == "trigger"
                    || mission.Code == "P28" && (currentKey == "next-activity" || currentKey == "time");
                if (selectsPractice) return focusAnswer;
            }
            return SavedPracticeIllustrationChoice(mission, session);
        }

        static bool UseConfirmedPurposeCopy(ActivitySession session,string code)
            =>session!=null && session.FocusVersion==FocusMissionCatalog.Version
                && new[]{"P09","P19","P24","P25","P26"}.Contains(code);
        static string BasicBodyFor(ActivitySession session,FocusMissionDefinition mission,FocusMissionStep instruction,string choice)
        {
            if (FocusAdditionalSlideContent.Supports(mission.Code))
                return FocusAdditionalSlideContent.Body(mission.Code, instruction.Key, choice, session.FocusVersion);
            // Current purpose contract: stopping still has an observation anchor.
            // Historical v4 keeps its original presentation and saved meaning.
            if(session!=null && session.FocusVersion==FocusMissionCatalog.Version
                && (mission.Code=="P21" || mission.Code=="P28")
                && instruction.Key=="practice" && choice=="잠시 멈춤")
                return "잠시 멈춰 몸이 닿는 감각을 살펴요.";
            return UseConfirmedPurposeCopy(session,mission.Code)?instruction.Body:
                FocusBasicSlideContent.Body(mission.Code,instruction.Key,instruction.Body,choice);
        }

        void BuildBasicFocusSlides(RectTransform root, FocusMissionDefinition mission, ActivitySession session, int step)
        {
            int revision = ++basicSlideRevision; string id = session.SessionId;
            Func<bool> current = () => root != null && view == root.gameObject && root.gameObject.activeInHierarchy
                && isActiveAndEnabled && screen == "focus-practice" && sessionId == id && basicSlideRevision == revision
                && focusAdjustmentCancel == null;
            Action<Action> act = action => { if (current()) action(); };
            var ink = FocusInk(mission); var accent = FocusAccent(mission); var muted = FocusMuted(mission);
            var instruction = step < 0 ? null : mission.Steps[step];
            bool additional = FocusAdditionalSlideContent.Supports(mission.Code);
            bool walking = instruction != null && IsFocusWalkingStep(session, instruction);
            var help = instruction == null || UseConfirmedPurposeCopy(session,mission.Code)
                ? Array.Empty<string>() : additional ? new[] { FocusAdditionalSlideContent.Help(mission.Code, session.FocusVersion) }
                : FocusBasicSlideContent.Help(mission.Code, instruction.Key);
            bool readingHelp = basicHelpPage >= 0 && help.Length > 0, transcript = basicTranscriptPage >= 0;
            bool reviewing = instruction != null && instruction.Kind == "review" && !readingHelp && !transcript;
            var records = reviewing ? BasicReviewRecords(session, step) : Array.Empty<FocusStepRecord>();
            // Help temporarily hides the review records. Keep the selected
            // review page so returning also restores its matching illustration.
            if (reviewing) basicReviewPage = Math.Min(basicReviewPage, Math.Max(0, records.Length - 1));
            root.GetComponent<FocusMobilePageLayout>().FixedContent = true;
            focusDrawing = null; focusPracticeClock = null; basicAudio = null;
            focusInteractionSession = id; focusInteractionStep = step;
            BuildFocusHeaderAction(root, false, () => act(CloseFocusPractice), ink);
            string progress = step < 0 ? "" : "안내 " + mission.Steps.Take(step + 1).Select((item, index) => index)
                .Count(index => FocusMissionCatalog.IsApplicable(mission, session.FocusStepRecords, index)) + "/"
                + mission.Steps.Select((item, index) => index).Count(index => FocusMissionCatalog.IsApplicable(mission, session.FocusStepRecords, index));
            if (readingHelp) progress = "도움말";
            if (transcript) progress = "이야기 " + (basicTranscriptPage + 1) + "/" + BasicTranscriptPages().Length;
            if (reviewing) progress = "확인 " + (basicReviewPage + 1) + "/" + Math.Max(1, records.Length);
            BuildFocusHeaderContext(root, progress, accent).name = "Basic.Progress";
            if (step < 0)
                FigmaMissionUi.Label(root, additional ? "추가 미션" : "기본 미션", 24, 86, 342, 24, 16, accent, false, TextAnchor.UpperCenter).name = "Basic.Mission";
            string title = step < 0 ? mission.Title : UseConfirmedPurposeCopy(session,mission.Code)
                ? instruction.Title : FocusBasicSlideContent.Title(mission.Code, instruction.Key, instruction.Title);
            string body = step < 0 ? additional ? FocusAdditionalSlideContent.Overview(mission.Code) : mission.Overview
                : BasicBodyFor(session,mission,instruction,BasicFocusChoice(mission,session,step));
            if (additional && instruction?.Kind == "plan") body = AdditionalPlanBody();
            string bodyName = step < 0 ? "Basic.Overview" : "Basic.Body";
            if (readingHelp) { body = string.Join("\n", help); bodyName = "Basic.Help"; }
            if (transcript) { title = "창가의 작은 화분"; body = BasicTranscriptPages()[basicTranscriptPage]; bodyName = "Basic.Transcript"; }
            if (reviewing && !additional) body = records.Length > 0 ? UseConfirmedPurposeCopy(session,mission.Code)
                ? instruction.Body : FocusBasicSlideContent.ReviewBody(mission.Code, records[basicReviewPage].Key) : "고른 내용이 없어도 마칠 수 있어요.";
            Text heading = null;
            if (step < 0)
            {
                heading = FigmaMissionUi.Label(root, title, 24, 122, 342, 42, 30, ink, true, TextAnchor.UpperCenter);
                heading.name = "Basic.Title";
            }
            var copy = FigmaMissionUi.Label(root, body, 24, 174, 342, 68, 22, muted, false, TextAnchor.UpperCenter); copy.name = bodyName; copy.lineSpacing = 1.15f;
            string pictureKey = step < 0 ? "overview" : readingHelp ? "guide-help" : transcript ? "transcript"
                : instruction.Kind == "plan" ? "plan-" + additionalPlanPage : instruction.Key;
            ApplyPracticeIllustrationTheme(root, mission, pictureKey);
            string pictureChoice = step < 0 ? "" : reviewing && records.Length > 0
                ? records[basicReviewPage].Value : BasicFocusChoice(mission, session, step);
            var icon = BuildPracticeIllustration(root, mission, pictureKey, pictureChoice,
                () => act(() => AdvanceBasicFocusSlide(id, step)), out var illustration);
            var hint = FigmaMissionUi.Label(root, BasicFocusActionHint(session, instruction, step, records.Length), 24, 507, 342, 28, 14, accent, false, TextAnchor.MiddleCenter);
            hint.name = "Basic.ActionHint";
            if (instruction != null && !readingHelp && !transcript && instruction.RequiredAnswer) icon.interactable = !string.IsNullOrWhiteSpace(focusAnswer);
            var viewport = FigmaMissionUi.Box(root, "Basic.AnswersViewport", 24, 545, 342, 220, Color.clear);
            viewport.GetComponent<Image>().raycastTarget = true; viewport.gameObject.AddComponent<RectMask2D>();
            var content = FigmaMissionUi.Rect(viewport, "Basic.Answers", 0, 0, 342, 1);
            var scroll = viewport.gameObject.AddComponent<ScrollRect>(); scroll.viewport = viewport; scroll.content = content;
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 30;
            float height = 1;
            if (step >= 0 && !readingHelp && !transcript)
            {
                if (additional && reviewing) height = BuildAdditionalReview(root, content, session, step, records, act, ink, accent);
                else if (reviewing) height = BuildBasicReview(content, session, step, records, act, ink, accent);
                else if (additional && instruction.Kind == "plan") height = BuildAdditionalPlan(root, content, mission, session, icon, hint, act, current);
                else if (additional && instruction.Kind == "draw") height = BuildAdditionalDrawing(content, mission, icon, hint, act, current);
                else if (instruction.Kind == "listen") height = BuildBasicListening(content, root, mission, session, current, act);
                else
                {
                    if (instruction.Options.Length > 0 || instruction.OptionalInput)
                        height = BuildBasicAnswers(root, content, mission, session, step, copy, icon, hint, act);
                    if (walking)
                    {
                        bool ready = EnsureWalkingGoal(session);
                        icon.interactable = ready;
                        height = BuildWalkingControls(root, content, mission, session, step, 342, ready, current);
                    }
                    else if (instruction.RecommendedSeconds > 0)
                        height = BuildBasicClock(root, content, mission, session, step, height > 1 ? height + 12 : 0, current);
                    if (instruction.Kind == "wait")
                    {
                        height = BuildBasicWait(content, session, height > 1 ? height : 0, act, ink, accent);
                    }
                }
            }
            var navigation = FigmaMissionUi.Rect(root, "Basic.Navigation", 24, 780, 342, 48);
            if (step >= 0)
                FigmaMissionUi.Button(navigation, "이전", 0, 0, 88, 48, () => act(() => TryBasicFocusBack()), Color.clear, muted, 15).name = "Basic.Previous";
            if (step >= 0 && help.Length > 0 && !readingHelp && !transcript)
                FigmaMissionUi.Button(navigation, "도움말", 246, 0, 96, 48, () => act(() =>
                {
                    PauseBasicFocusActivity(); bool saved = SaveFocusDraft();
                    if (additional && !saved) return;
                    basicHelpPage = 0; ShowFocusPractice();
                }), Color.clear, accent, 15).name = "Basic.HelpToggle";
            BuildFocusHeaderAction(root, true, () => act(() => ShowFocusEndPrompt(root, mission, id)), muted);
            var layout = root.gameObject.AddComponent<FocusGuidedSlideLayout>();
            layout.Icon = (RectTransform)icon.transform; layout.Illustration = illustration; layout.ActionHint = hint.rectTransform;
            layout.Viewport = viewport; layout.Content = content; layout.ContentHeight = height;
            layout.Navigation = navigation; layout.Notice = notice;
            layout.Heading = heading; layout.Copy = copy; layout.MinimumAnswerHeight = 100;
            if (walking && !additional)
            {
                layout.KeepAnswersVisible = true;
                layout.MinimumAnswerHeight = height;
            }
            if (additional)
            {
                if (reviewing && additionalReviewPage + 1 < additionalReviewPages.Length)
                    hint.text = "아이콘을 눌러 다음 내용";
                layout.KeepAnswersVisible = true;
                layout.MinimumAnswerHeight = Math.Max(80, height);
                layout.StableAnswerHeight = AdditionalAnswerReservation(mission.Code);
                // Use the actual font's overview height (including line spacing),
                // not a guessed two-line height, as the shared anchor for every slide.
                string currentCopy = copy.text;
                copy.text = FocusAdditionalSlideContent.Overview(mission.Code);
                layout.StableReadingBottom = 174 + Math.Max(54, Mathf.Ceil(copy.preferredHeight)) + 18;
                copy.text = currentCopy;
                // The existing drawing/input widgets take priority over decorative space.
                // Normal slides keep the same visual centre; long user review text alone may scroll.
            }
            layout.Refresh();
        }

        string BasicFocusActionHint(ActivitySession session, FocusMissionStep instruction, int step, int reviewCount)
        {
            if (basicHelpPage >= 0) return "아이콘을 눌러 돌아가기";
            if (basicTranscriptPage >= 0) return "아이콘을 눌러 " + (basicTranscriptPage + 1 < BasicTranscriptPages().Length ? "다음" : "듣기로 돌아가기");
            if (step < 0) return session.Status == ParticipationState.Selected ? "아이콘을 눌러 시작" : "아이콘을 눌러 이어하기";
            if (instruction.Kind == "review" && basicReviewPage + 1 < reviewCount) return "아이콘을 눌러 다음 항목";
            if (instruction.Kind == "wait") return "행동을 마쳤다면 아이콘을 눌러요";
            if (instruction.Kind == "plan") return additionalPlanPage < 2 ? "아이콘을 눌러 다음" :
                string.IsNullOrWhiteSpace(focusAnswer) ? "할 일이나 계획을 하나 남겨요" : "아이콘을 눌러 계획 확인";
            if (instruction.Kind == "draw" && FocusDrawingData.Decode(focusAnswer).Count == 0) return "아래에 선을 하나 그려요";
            if (instruction.RequiredAnswer && string.IsNullOrWhiteSpace(focusAnswer))
                return "아래에서 한 가지를 선택해 주세요";
            if ((instruction.Kind == "choice" || instruction.Kind == "input") && string.IsNullOrEmpty(focusAnswer))
                return "아이콘을 눌러 건너뛰기";
            string action = instruction.ActionLabel == "계속" ? "다음" : instruction.ActionLabel == "완료" ? "마치기" : instruction.ActionLabel;
            return "아이콘을 눌러 " + action;
        }

        float BuildBasicAnswers(RectTransform root, Transform parent, FocusMissionDefinition mission, ActivitySession session,
            int step, Text copy, Button icon, Text hint, Action<Action> act)
        {
            var instruction = mission.Steps[step]; var options = instruction.Options;
            var buttons = new Button[options.Length]; InputField input = null;
            Action refresh = () =>
            {
                for (int i = 0; i < buttons.Length; i++) StyleGuidedChoice(buttons[i], focusAnswer == options[i], FocusAccent(mission), FocusInk(mission));
                if (instruction.RequiredAnswer) icon.interactable = !string.IsNullOrWhiteSpace(focusAnswer);
                copy.text = BasicBodyFor(ActiveSession(),mission,instruction,BasicFocusChoice(mission,ActiveSession(),step));
                var art = root.GetComponentInChildren<FocusPracticeIllustration>(false);
                if (art != null)
                {
                    art.Configure(mission.Code, instruction.Key, BasicFocusChoice(mission, ActiveSession(), step), FocusAccent(mission));
                    ApplyPracticeIllustrationContext(art, mission, ActiveSession());
                }
                var additionalArt = root.GetComponentInChildren<AdditionalMissionIllustration>(false);
                if (additionalArt != null) additionalArt.Configure(mission.Code, instruction.Key, BasicFocusChoice(mission, ActiveSession(), step), FocusAccent(mission));
                hint.text = BasicFocusActionHint(ActiveSession(), instruction, step, 0);
            };
            bool wide = options.Any(option => option.Length > 11);
            int columns = wide ? 1 : 2; float width = wide ? 342 : 168;
            for (int i = 0; i < options.Length; i++)
            {
                string option = options[i];
                buttons[i] = FigmaMissionUi.Button(parent, option, (i % columns) * 174, (i / columns) * 54, width, 48, () => act(() =>
                {
                    focusAnswer = option; focusDirty = true;
                    if (input != null) input.SetTextWithoutNotify(focusAnswer);
                    refresh();
                    if (FocusAdditionalSlideContent.Supports(mission.Code) && (!SaveFocusDraft() || !MarkFocusPracticeStarted())) return;
                    if (instruction.Kind == "choice") AdvanceBasicFocusSlide(session.SessionId, step);
                    else SaveFocusDraft();
                }), Color.white, FocusInk(mission), 15);
                buttons[i].name = "Focus.Option." + option;
            }
            float height = Mathf.CeilToInt(options.Length / (float)columns) * 54;
            if (instruction.OptionalInput)
            {
                input = FigmaMissionUi.Input(parent, instruction.InputHint ?? "짧게 남기기 · 선택", 0, height, 342, 88, 500);
                input.name = "Focus.AnswerInput"; input.SetTextWithoutNotify(focusAnswer); focusAnswerInput = input;
                input.onValueChanged.AddListener(value => act(() => { focusAnswer = value; focusDirty = true; refresh();
                    if (FocusAdditionalSlideContent.Supports(mission.Code) && !string.IsNullOrWhiteSpace(value)) MarkFocusPracticeStarted(); }));
                input.onEndEdit.AddListener(value => act(() => SaveFocusDraft()));
                AttachFocusKeyboard(root, input, instruction.Title, FigmaMissionUi.Hex(mission.BackgroundHex), FocusAccent(mission));
                height += 100;
            }
            refresh(); return height;
        }

        float BuildBasicClock(RectTransform root, Transform parent, FocusMissionDefinition mission, ActivitySession session,
            int step, float top, Func<bool> current, float width = 342, bool walkingFallback = false)
        {
            float buttonWidth = (width - 10) / 2;
            var timeDisplay = FocusPracticeTimeDisplay.Create(parent, 0, top, width, 28, FocusMuted(mission), FocusAccent(mission));
            var toggle = FigmaMissionUi.Button(parent, "집중 시작", 0, top + 36, buttonWidth, 48, () => { }, Color.white, FocusAccent(mission), 15);
            toggle.name = "Focus.TimerToggle";
            focusPracticeClock = (walkingFallback ? parent.gameObject : root.gameObject).AddComponent<FocusPracticeClock>();
            focusPracticeClock.TimeDisplay = timeDisplay; focusPracticeClock.Toggle = toggle;
            bool basicSlide = UsesBasicFocusSlides(session);
            int savedElapsed = session.FocusStepRecords[step].ElapsedSeconds;
            focusPracticeClock.ElapsedSeconds = basicSlide ? Math.Max(basicElapsed, savedElapsed) : savedElapsed;
            focusPracticeClock.Persist = elapsed =>
            {
                var active = ActiveSession();
                if (!current() || active?.InstructionStep != step) return true;
                if (!basicSlide) return elapsed <= active.FocusStepRecords[step].ElapsedSeconds
                    || FocusSaved(Service.SaveFocusElapsed(session.SessionId, step, elapsed));
                basicElapsed = Math.Max(basicElapsed, elapsed);
                return SaveBasicFocusActivity(active);
            };
            var shorten=FigmaMissionUi.Button(parent,"너무 길어요",buttonWidth + 10,top+36,buttonWidth,48,
                ()=>{if(current())ShowFocusShortenPrompt(root,mission,session.SessionId,step);},FigmaMissionUi.Warm,FigmaMissionUi.Brown,15);
            shorten.name="Focus.TooLong";BindFocusAdjustmentClock(root,mission,session.SessionId,step,shorten);
            focusPracticeClock.Initialize();
            // A modal or a disposed slide must not start a timer from an old callback.
            toggle.onClick.RemoveAllListeners();
            var ownedClock = focusPracticeClock;
            toggle.onClick.AddListener(() => { if (current() && ownedClock.isActiveAndEnabled) ownedClock.ToggleRunning(); });
            GardenSfxButton.Attach(toggle);
            if (basicResumeClock && basicSlide) { basicResumeClock = false; if (!walkingFallback) focusPracticeClock.ToggleRunning(); }
            return top + 84;
        }

        float BuildBasicReview(Transform parent, ActivitySession session, int step, FocusStepRecord[] records,
            Action<Action> act, Color ink, Color accent)
        {
            if (records.Length == 0) return 1;
            var record = records[basicReviewPage];
            var text = FigmaMissionUi.Label(parent, record.Value, 12, 0, 318, 48, 18, ink, true);
            text.name = "Basic.ReviewValue"; float height = Math.Max(48, text.preferredHeight + 8);
            text.rectTransform.sizeDelta = new Vector2(318, height);
            FigmaMissionUi.Button(parent, "수정", 114, height + 12, 114, 48, () => act(() =>
            {
                if (!SaveFocusDraft()) return;
                int target = session.FocusStepRecords.FindIndex(item => item.Key == record.Key);
                if (FocusSaved(Service.MoveFocusStep(session.SessionId, target))) ShowFocusPractice();
            }), Color.white, accent, 15).name = "Basic.ReviewEdit";
            return height + 60;
        }

        float BuildBasicWait(Transform parent, ActivitySession session, float top, Action<Action> act, Color ink, Color accent)
        {
            string trigger = session.FocusStepRecords.FirstOrDefault(record => record.Key == "trigger")?.Value;
            string activity = session.FocusStepRecords.FirstOrDefault(record => record.Key == "activity")?.Value;
            string plan = (string.IsNullOrEmpty(trigger) ? "정한 생활 행동 뒤" : trigger) + " · " + (string.IsNullOrEmpty(activity) ? "편한 실습" : activity);
            var label = FigmaMissionUi.Label(parent, plan, 8, top, 326, 48, 16, ink, false, TextAnchor.MiddleCenter);
            label.name = "Basic.WaitPlan"; float height = Math.Max(48, label.preferredHeight + 8);
            label.rectTransform.sizeDelta = new Vector2(326, height);
            FigmaMissionUi.Button(parent, "나중에 이어하기", 58, top + height + 8, 226, 48,
                () => act(CloseFocusPractice), Color.white, accent, 15).name = "Focus.ContinueLater";
            return top + height + 56;
        }

        float BuildBasicListening(Transform parent, RectTransform root, FocusMissionDefinition mission, ActivitySession session,
            Func<bool> current, Action<Action> act)
        {
            string route = session.FocusStepRecords.FirstOrDefault(record => record.Key == "route")?.Value;
            if (route == "상대의 이야기") return 1;
            var player = parent.gameObject.AddComponent<FocusAudioPlayer>(); basicAudio = player;
            player.StartPractice=MarkFocusPracticeStarted;
            player.Source = parent.gameObject.AddComponent<AudioSource>(); player.Source.playOnAwake = false;
            player.Source.clip = Resources.Load<AudioClip>("FocusMissions/Audio/P24-story");
            player.Status = FigmaMissionUi.Label(parent, "", 0, 0, 342, 44, 14, FocusMuted(mission), false, TextAnchor.MiddleCenter);
            player.Status.name = "Basic.AudioStatus";
            var track = FigmaMissionUi.Box(parent, "음성 재생 구간", 37, 50, 268, 4, FocusCircleColor(mission));
            player.Progress = FigmaMissionUi.Box(parent, "음성 재생 위치", 37, 50, 0, 4, FocusAccent(mission)).GetComponent<Image>();
            player.Duration = FigmaMissionUi.Label(parent, "", 0, 60, 342, 24, 14, FocusMuted(mission), false, TextAnchor.MiddleCenter);
            player.Toggle = FigmaMissionUi.Button(parent, "이야기 듣기", 0, 94, 166, 48, () => { }, FocusAccent(mission), Color.white, 15);
            player.Toggle.name = "Focus.AudioToggle";
            player.Replay = FigmaMissionUi.Button(parent, "다시 듣기", 176, 94, 166, 48, () => { }, Color.white, FocusAccent(mission), 15);
            player.Replay.name = "Focus.AudioReplay";
            FigmaMissionUi.Button(parent, "이야기 글 보기", 0, 152, 342, 48, () => act(() =>
            {
                if(!MarkFocusPracticeStarted())return;
                PauseBasicFocusActivity(); SaveFocusDraft(); basicTranscriptPage = 0; ShowFocusPractice();
            }), Color.clear, FocusAccent(mission), 15).name = "Focus.AudioTranscript";
            player.Initialize();
            if (basicAudioStarted) player.RestorePaused(basicAudioPosition);
            return 200;
        }

        void AdvanceBasicFocusSlide(string id, int step)
        {
            var session = ActiveSession(); var mission = FocusMissionCatalog.FindForSession(session);
            if (session == null || session.SessionId != id || mission == null) return;
            if (basicHelpPage >= 0)
            {
                basicHelpPage = -1;
                ShowFocusPractice(); return;
            }
            if (basicTranscriptPage >= 0)
            {
                if (++basicTranscriptPage >= BasicTranscriptPages().Length) basicTranscriptPage = -1;
                ShowFocusPractice(); return;
            }
            if (step >= 0 && mission.Steps[step].Kind == "review" && additionalReviewPage + 1 < additionalReviewPages.Length)
            { additionalReviewPage++; ShowFocusPractice(); return; }
            if (step >= 0 && mission.Steps[step].Kind == "review" && basicReviewPage + 1 < BasicReviewRecords(session, step).Length)
            { basicReviewPage++; ShowFocusPractice(); return; }
            if (step >= 0 && mission.Steps[step].Kind == "plan" && additionalPlanPage < 2)
            {
                if (!SaveFocusDraft()) return;
                additionalPlanPage++; ShowFocusPractice(); return;
            }
            if (step < 0 && session.Status != ParticipationState.Selected)
            { basicOverview = false; ShowFocusPractice(); return; }
            if (step < 0) basicOverview = false;
            // Completion, branch skipping and receipts remain owned by the existing service.
            PauseBasicFocusActivity();
            AdvanceFocus(id, step);
        }

        bool TryBasicFocusBack()
        {
            PauseBasicFocusActivity();
            if (basicHelpPage < 0 && additionalReviewPage > 0)
            {
                if (!SaveFocusDraft()) return true;
                additionalReviewPage--; ShowFocusPractice(); return true;
            }
            if (basicHelpPage >= 0 || basicTranscriptPage >= 0 || basicReviewPage > 0)
            {
                bool saved = SaveFocusDraft();
                if (FocusAdditionalSlideContent.Supports(FocusMissionCatalog.FindForSession(ActiveSession())?.Code) && !saved) return true;
                if (basicHelpPage >= 0) basicHelpPage = -1;
                else if (basicTranscriptPage >= 0) basicTranscriptPage--;
                else basicReviewPage--;
                ShowFocusPractice(); return true;
            }
            if (!SaveFocusDraft()) return true;
            var session = ActiveSession();
            if (!basicOverview && session.InstructionStep < session.FocusStepRecords.Count
                && FocusMissionCatalog.FindForSession(session).Steps[session.InstructionStep].Kind == "plan" && additionalPlanPage > 0)
            { additionalPlanPage--; ShowFocusPractice(); return true; }
            if (basicOverview) { CloseFocusPractice(); return true; }
            if (session.InstructionStep == 0) { basicOverview = true; ShowFocusPractice(); return true; }
            var mission = FocusMissionCatalog.FindForSession(session); int previous = session.InstructionStep - 1;
            while (previous > 0 && !FocusMissionCatalog.IsApplicable(mission, session.FocusStepRecords, previous)) previous--;
            if (FocusSaved(Service.MoveFocusStep(session.SessionId, previous))) ShowFocusPractice();
            return true;
        }
    }
}

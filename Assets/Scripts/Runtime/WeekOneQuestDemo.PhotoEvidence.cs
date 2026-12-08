using System;
using System.Linq;
using CapstoneDesign.Prototype;
using CapstoneDesign.Runtime.LocalState;
using UnityEngine;
using UnityEngine.UI;

namespace CapstoneDesign.Runtime
{
    public sealed partial class WeekOneQuestDemo
    {
        PhotoVerificationService photoService;
        string photoRenderedStatus;
        string photoViewSession;
        float nextPhotoPoll;
        PhotoVerificationService Photos => photoService??(photoService=new PhotoVerificationService(null));
#if UNITY_EDITOR
        public void SetPhotoProviderForValidation(IMissionPhotoProvider provider) { photoService=new PhotoVerificationService(provider); }
#endif
        bool NeedsPhotoChoice(ActivitySession session) => CameraMissionPolicy.Ready(session)
            && (!session.PhotoPromptHandled||!string.IsNullOrEmpty(session.PendingPhotoId));
        public void TickMissionPhoto()
        {
            if(!opened||screen!="focus-photo"||Time.unscaledTime<nextPhotoPoll)return;
            nextPhotoPoll=Time.unscaledTime+.3f;
            var s=ActiveSession();
            if(s==null||string.IsNullOrEmpty(s.PendingPhotoId))return;
            var result=Photos.Poll(s.PendingPhotoId,s.PendingPhotoTarget,Time.realtimeSinceStartupAsDouble);
            if(result.status!=photoRenderedStatus)ShowMissionPhoto();
        }
        public void ShowMissionPhoto()
        {
            if(!FocusReflectionReady(out var s)||!CameraMissionPolicy.Ready(s))return;
            var previousScroll=screen=="focus-photo"&&photoViewSession==s.SessionId?pageViewport?.GetComponent<ScrollRect>():null;
            Vector2 position=previousScroll==null?Vector2.zero:previousScroll.content.anchoredPosition;
            var target=CameraMissionPolicy.Target(s);
            var result=string.IsNullOrEmpty(s.PendingPhotoId)?null:Photos.Poll(s.PendingPhotoId,target,Time.realtimeSinceStartupAsDouble);
            photoRenderedStatus=result?.status;
            var root=BeginFigmaPage("focus-photo",ShowMissionPhoto,FigmaMissionUi.Background);
            var frame=activityFrame;
            Func<bool> current=()=>this!=null&&opened&&frame!=null&&frame==activityFrame&&frame.activeInHierarchy&&screen=="focus-photo";
            FigmaHeader(root,"사진으로 남겨볼까요?","");
            var body=FigmaScroll(root,100,500,1);pageViewport.name="Photo.Scroll";
            bool bonus=CameraMissionPolicy.BonusAvailable(Service.Snapshot,s,Balance.PhotoVerificationNutrient,Balance.PhotoVerificationDailyLimit);
            var reward=FigmaMissionUi.Rect(body,"Photo.Reward",73,0,244,40);
            if(bonus)
            {
                FigmaMissionUi.Label(reward,"추가 코인",0,0,112,40,22,FigmaMissionUi.Green,true,TextAnchor.MiddleCenter).name="Photo.BonusLabel";
                var coin=FigmaMissionUi.Rect(reward,"Photo.BonusIcon",124,3,34,34).gameObject.AddComponent<PrototypeUiIcon>();
                coin.symbol=PrototypeUiIcon.Symbol.Coin;coin.raycastTarget=false;
                FigmaMissionUi.Label(reward,"+"+Balance.PhotoVerificationNutrient,166,0,78,40,30,FigmaMissionUi.Green,true,TextAnchor.MiddleLeft).name="Photo.Bonus";
            }
            else FigmaMissionUi.Label(reward,"추가 보상 없이 사진만 남겨요.",0,0,244,40,14,FigmaMissionUi.Muted,false,TextAnchor.MiddleCenter).name="Photo.Bonus";
            // Native cancellation can arrive before its JPG is removed. Always
            // restore the capture action instead of showing an unusable result.
            string photoId=result?.status=="cancelled"?null:result?.id??s.Photo?.Id;
            bool visible=BuildMissionPhotoPreview(body,photoId,24,108,342,340,out var photoFrame);
            bool busy=result?.status=="capturing"||result?.status=="processing";
            RectTransform prompt=null;
            if(!visible)
            {
                // The entire placeholder is the camera action. It shares the same
                // guarded capture/save path as the former separate footer button.
                photoFrame.name="Photo.Capture";
                FigmaMissionUi.CenterPivot(photoFrame);
                var image=photoFrame.GetComponent<Image>();image.raycastTarget=true;
                var capture=photoFrame.gameObject.AddComponent<Button>();capture.targetGraphic=image;
                capture.interactable=!busy;
                capture.onClick.AddListener(()=>{if(current()&&!busy)StartMissionPhoto(s.SessionId);});
                photoFrame.gameObject.AddComponent<FocusControlFeedback>().Control=capture;
                GardenSfxButton.Attach(capture);
                prompt=FigmaMissionUi.Rect(photoFrame,"Photo.Prompt",16,120,310,86);
                FigmaMissionUi.Label(prompt,target=="book"?"종이책":"컵 or 병",0,0,310,48,32,FigmaMissionUi.Green,true,TextAnchor.MiddleCenter).name="Photo.Target";
                FigmaMissionUi.Label(prompt,busy?(result.status=="capturing"?"촬영을 마치고 돌아오세요.":"사진을 준비하고 있어요…"):"사진 한 장으로 남겨요.",0,52,310,30,17,FigmaMissionUi.Muted,false,TextAnchor.MiddleCenter).name="Photo.Caption";
            }
            string status=result==null?(s.Photo==null?"사진은 기기 안에서만 확인해요.":PhotoStatus(s.Photo)):
                result.status=="matched"?"✓ "+(result.label=="cup"?"컵":result.label=="bottle"?"병":"종이책")+"을 찾았어요":
                result.status=="not_found"?"사진에서 "+CameraMissionPolicy.TargetName(target)+"을 찾지 못했어요.\n이대로 등록할까요?":
                result.status=="processing"?"사진에서 대상을 확인하고 있어요…":
                result.status=="capturing"?"촬영을 마치거나 아래에서 건너뛸 수 있어요.":
                result.status=="cancelled"?"촬영을 취소했어요. 다시 찍거나 건너뛰어도 괜찮아요.":"지금은 사진을 자동으로 확인하기 어려워요.\n"+(visible?"사진을 직접 확인하고 등록할 수 있어요.":"다시 찍거나 사진 없이 이어갈 수 있어요.");
            var statusLabel=FigmaMissionUi.Label(body,status,24,460,342,48,16,result?.status=="matched"?FigmaMissionUi.Green:FigmaMissionUi.Ink,true);
            statusLabel.name="Photo.Status";
            var privacy=FigmaMissionUi.Label(body,"사진은 이 기기에만 보관하며, 기록에서 사진만 지울 수 있어요.\n사진 확인은 실제 활동 수행 여부를 판단하지 않아요.",24,516,342,52,13,FigmaMissionUi.Muted);
            privacy.name="Photo.Privacy";
            bool canRegister=visible&&result!=null&&!busy&&result.status!="cancelled";
            bool existing=s.Photo!=null&&result==null;
            bool paired=canRegister||existing;
            var footer=FigmaMissionUi.Box(root,"Photo.Actions",0,700,390,paired?126:64,FigmaMissionUi.Background);
            if(canRegister||existing)
            {
                var captured=result;
                FigmaMissionUi.Button(footer,existing?"이 사진으로 이어가기":result.status=="matched"?"확인하고 등록":"직접 확인하고 등록",24,8,342,52,()=>{
                    if(!current())return;
                    if(existing)ShowFocusEmotion();else RegisterMissionPhoto(s.SessionId,captured);
                }).name="Photo.Register";
                FigmaMissionUi.Button(footer,"다시 찍기",24,70,104,44,()=>{if(current())StartMissionPhoto(s.SessionId);},Color.white,FigmaMissionUi.Green,14).name="Photo.Retake";
            }
            var skip=FigmaMissionUi.Button(footer,"사진 없이 넘기기",paired?140:24,paired?70:8,paired?226:342,44,
                ()=>{if(current())SkipMissionPhoto(s.SessionId);},Color.clear,FigmaMissionUi.Green,14);
            skip.name="Photo.Skip";
            var skipBorder=FigmaMissionUi.Rect(skip.transform,"Photo.SkipBorder",0,0,0,0);
            skipBorder.anchorMin=Vector2.zero;skipBorder.anchorMax=Vector2.one;
            skipBorder.offsetMin=skipBorder.offsetMax=Vector2.zero;
            var outline=skipBorder.gameObject.AddComponent<GardenOutlineFrame>();
            outline.Radius=16;outline.Thickness=1.5f;outline.color=FigmaMissionUi.Green;outline.raycastTarget=false;
            // The transparent root keeps the full touch area; only the perimeter
            // receives button tints, so the centre never becomes a filled panel.
            skip.targetGraphic=outline;
            var layout=ConfigureGardenPage(root,body,1,footer,paired?126:64,top:100);
            var photoLayout=root.gameObject.AddComponent<MissionPhotoLayout>();
            photoLayout.Page=layout;photoLayout.Reward=reward;
            photoLayout.Photo=photoFrame;photoLayout.Prompt=prompt;
            photoLayout.Preview=photoFrame.GetComponentInChildren<RawImage>();
            photoLayout.Status=statusLabel;photoLayout.Privacy=privacy;
            Canvas.ForceUpdateCanvases();photoLayout.Refresh();
            photoViewSession=s.SessionId;
            var scroll=pageViewport.GetComponent<ScrollRect>();scroll.StopMovement();scroll.content.anchoredPosition=position;
            CourseRecordsLayout.ClampScroll(scroll.viewport);
        }
        void StartMissionPhoto(string id)
        {
            var s=ActiveSession();if(s?.SessionId!=id||!CameraMissionPolicy.Ready(s))return;
            string next=Guid.NewGuid().ToString("N");
            if(!FocusSaved(Service.BeginPhotoCapture(id,next,CameraMissionPolicy.Target(s))))return;
            Photos.Delete(s.PendingPhotoId);
            Photos.Start(next,CameraMissionPolicy.Target(s));ShowMissionPhoto();
        }
        void RegisterMissionPhoto(string id,PhotoVerificationResult result)
        {
            var s=ActiveSession();
            if(s?.SessionId!=id||result==null||s.PendingPhotoId!=result.id||Photos.ReadPhoto(result.id)==null)return;
            if(!FocusSaved(Service.RegisterPhoto(id,result.ToPhoto(result.status!="matched"))))return;
            GardenSfxPlayer.Play(GardenSfxCue.RecordSaved);
            Photos.Delete(s.Photo?.Id);ShowFocusEmotion();
        }
        void SkipMissionPhoto(string id)
        {
            var s=ActiveSession();if(s?.SessionId!=id)return;
            if(!FocusSaved(Service.SkipPhoto(id)))return;
            Photos.Delete(s.PendingPhotoId);Photos.Delete(s.Photo?.Id);ShowFocusEmotion();
        }
        static string PhotoStatus(MissionPhoto photo) => photo.UserConfirmed?"✓ 직접 확인한 사진":"✓ 자동으로 대상을 확인한 사진";
        bool BuildMissionPhotoPreview(Transform root,string id,float x,float y,float width,float height) =>
            BuildMissionPhotoPreview(root,id,x,y,width,height,out _);
        bool BuildMissionPhotoPreview(Transform root,string id,float x,float y,float width,float height,out RectTransform frame)
        {
            frame=FigmaMissionUi.Box(root,"사진 미리보기",x,y,width,height,FigmaMissionUi.Soft,16);
            var bytes=Photos.ReadPhoto(id);if(bytes==null)return false;
            var texture=new Texture2D(2,2,TextureFormat.RGB24,false);
            if(!ImageConversion.LoadImage(texture,bytes,true)||texture.width>1280||texture.height>1280)
            { if(Application.isPlaying)Destroy(texture);else DestroyImmediate(texture);return false; }
            float scale=Mathf.Min(width/texture.width,height/texture.height);
            float w=texture.width*scale,h=texture.height*scale;
            var rect=FigmaMissionUi.Rect(frame,"Photo.Preview",(width-w)/2,(height-h)/2,w,h);
            var image=rect.gameObject.AddComponent<RawImage>();image.texture=texture;image.raycastTarget=false;
            rect.gameObject.AddComponent<MissionPhotoTextureOwner>().Texture=texture;
            return true;
        }
        float BuildMissionPhotoRecord(Transform root,ActivitySession s,float y)
        {
            if(s.Photo==null)return y;
            y=BuildFocusRecordCard(root,"함께한 사진",PhotoStatus(s.Photo)+"\n"+LocalTime(s.Photo.CapturedUtc),y);
            bool visible=BuildMissionPhotoPreview(root,s.Photo.Id,24,y,342,230,out _);
            if(!visible)FigmaMissionUi.Label(root,"사진 파일을 찾지 못했어요.\n활동 기록과 보상은 그대로 남아 있어요.",40,y+70,310,70,16,FigmaMissionUi.Muted);
            y+=246;
            FigmaMissionUi.Button(root,"사진만 삭제",24,y,342,48,()=>{
                if(!FocusSaved(Service.DeletePhoto(s.SessionId)))return;
                Photos.Delete(s.Photo.Id);ShowFocusRecord(s.SessionId);
            },Color.white,FigmaMissionUi.Green).name="Photo.Delete";
            return y+64;
        }
    }
    public sealed class MissionPhotoTextureOwner : MonoBehaviour
    {
        public Texture2D Texture;
        void OnDestroy(){if(Texture!=null){if(Application.isPlaying)Destroy(Texture);else DestroyImmediate(Texture);}}
    }
}

using System;
using System.Linq;
using Nx.Input;
using RimWorld;
using UnityEngine;
using Verse;

namespace Nx.Game
{
    // An ordinary Verse window in the active game. Navigation uses the actual
    // rectangles drawn this frame, including after a change in interface scale.
    sealed partial class GamepadWindow : Window
    {
        readonly ProfileStore store;
        readonly Action closed;
        readonly MainButtonDef[] shortcuts;
        readonly string[] shortcutNames;
        readonly bool russian;
        readonly Rect[] targets=new Rect[32];
        readonly string[] captions=new string[ControlProfile.ButtonCount];
        readonly string[] values=new string[4];
        readonly string[] hints=new string[14];
        readonly string[] bindings=new string[ControlProfile.ButtonCount];
        internal static readonly string[] Names={"A","B","X","Y","L","R","ZL","ZR","−","←","↑","→","↓"};
        static readonly string[] ru={"Выбрать","Назад","Проекты / ввод","Действия","Предыдущий","Следующий",
            "Приблизить","Отдалить","Пауза","Повернуть влево","Быстрее","Повернуть вправо","Медленнее"};
        static readonly string[] en={"Select","Back","Architect / type","Context menu","Previous","Next",
            "Zoom in","Zoom out","Pause","Rotate left","Faster","Rotate right","Slower"};
        static readonly string[] fieldsRu={"Скорость курсора","Мёртвая зона стиков","Скорость камеры","Долгое касание"};
        static readonly string[] fieldsEn={"Cursor speed","Stick dead zone","Camera speed","Long press"};
        ControlProfile draft;
        int page,selected=-1,count,first,group;
        SceneButtons previous;
        DialogRepeat repeat;
        bool snap=true,failed;
        string feedback;
        string T(string ruText,string enText) => russian ? ruText : enText;
        bool ProfileDirty => draft.Bits!=store.Saved.Bits || draft.Bindings!=store.Saved.Bindings;
        bool Dirty => ProfileDirty || draftLimit!=initialLimit || draftScale!=initialScale ||
            draftFps!=initialFps;

        internal GamepadWindow(ProfileStore store,Action closed)
        {
            this.store=store;
            this.closed=closed;
            draft=store.Saved;
            russian=LanguageDatabase.activeLanguage?.folderName?.StartsWith("Russian",StringComparison.OrdinalIgnoreCase)==true;
            shortcuts=Current.ProgramState==ProgramState.Playing && Current.Game!=null ?
                DefDatabase<MainButtonDef>.AllDefsListForReading
                    .Where(b=>b.buttonVisible && b.Worker.Visible).OrderBy(b=>b.order).ToArray() :
                Array.Empty<MainButtonDef>();
            shortcutNames=shortcuts.Select(b=>b.LabelCap.ToString()).ToArray();
            page=shortcuts.Length==0 ? 1 : 0;
            PrepareRates();
            layer=WindowLayer.Dialog;
            forcePause=preventCameraMotion=absorbInputAroundWindow=true;
            closeOnCancel=true;
            closeOnAccept=closeOnClickedOutside=doCloseX=doCloseButton=false;
            Refresh();
        }

        public override Vector2 InitialSize => new Vector2(Math.Min(872,UI.screenWidth-20),Math.Min(564,UI.screenHeight-20));
        public override void PostClose()
        {
            base.PostClose();
            closed();
        }
        public override void OnCancelKeyPressed()
        {
            if (selected>=0) { selected=-1; Refresh(); }
            else base.OnCancelKeyPressed();
        }

        void Refresh()
        {
            for (int i=0;i<captions.Length;i++) {
                captions[i]=Names[i]+"     "+(russian ? ru : en)[draft.ActionFor(i)];
                bindings[draft.ActionFor(i)]=Names[i];
            }
            RefreshHints();
            values[0]=Math.Round(draft.Value(0)*100.0/920)+" %";
            values[1]=draft.Value(1)+" %";
            values[2]=Math.Round(draft.Value(2)*100.0/700)+" %";
            values[3]=draft.Value(3)+T(" мс"," ms");
            feedback=failed ? T("Не удалось записать настройки. Проверьте карту памяти.","Could not save. Check the SD card.") :
                store.Status==ProfileStatus.ReadOnly && (ProfileDirty || page is 1 or 2) ?
                    T("Файл настроек доступен только для чтения.","The settings file is read-only.") :
                selected>=0 ? T("Теперь выберите вторую кнопку для обмена.","Select another button to swap their actions.") :
                draftScale!=initialScale ? T("После применения подтвердите масштаб в течение 10 секунд.",
                                            "After applying, confirm the new UI scale within 10 seconds.") :
                page==3 ? T("Лимит действует до выхода из игры. Настройка счётчика сохраняется.",
                            "The cap lasts until you quit. Your FPS counter setting is saved.") :
                page==4 && ProfileDirty ? T("Здесь показана новая раскладка. Сохраните её, чтобы применить.","This preview uses the new bindings. Save to apply them.") :
                page==4 ? T("Касание — выбор, удержание — приказ. Двигайте карту двумя пальцами, сводите их для отдаления.",
                            "Tap to select, hold for orders. Drag with two fingers to pan the map, pinch to zoom.") :
                page==2 ? T("Выберите две кнопки, чтобы обменять их действия.","Choose two buttons to swap their actions.") :
                page==1 ? T("Удерживайте левый стик нажатым для точного движения курсора.","Hold the left stick button to move the cursor precisely.") :
                T("Нажмите правый стик, чтобы открыть или закрыть это окно.","Press the right stick to open or close this window.");
        }

        void ChangePage(int next)
        {
            if (next==page || (next==0 && shortcuts.Length==0)) return;
            page=next;
            selected=-1;
            count=0;
            snap=true;
            repeat.Disarm();
            Refresh();
        }

        internal bool Navigate(in SceneSample frame,VirtualPointer pointer,bool stick)
        {
            var c=frame.Routed.Controls;
            var direction=frame.Routed.Directions;
            var edges=frame.Held & ~previous;
            previous=frame.Held;
            bool step=repeat.Step(direction,Environment.TickCount64);
            if (c.Connected==0 || c.Contacts>0 || c.Select!=0 || c.Cancel!=0 || pointer.Down || stick) {
                snap=false;
                repeat.Disarm();
                return false;
            }
            int start=shortcuts.Length==0 ? 1 : 0;
            var shoulder=edges&(SceneButtons.L|SceneButtons.R);
            if (shoulder==SceneButtons.L) ChangePage(page==start ? 4 : page-1);
            if (shoulder==SceneButtons.R) ChangePage(page==4 ? start : page+1);
            if (count<=first || (!step && !snap)) return false;
            float offsetX=windowRect.x+Margin,offsetY=windowRect.y+Margin;
            float x=pointer.X*(UI.screenWidth-1)/1279f-offsetX;
            float y=pointer.Y*(UI.screenHeight-1)/719f-offsetY;
            int destination=snap ? first : -1;
            if (!snap) {
                bool vertical=direction==DirectionButtons.Up || direction==DirectionButtons.Down;
                if (!vertical && direction!=DirectionButtons.Left && direction!=DirectionButtons.Right) return false;
                int sign=direction==DirectionButtons.Left || direction==DirectionButtons.Up ? -1 : 1;
                // A tab above the grid can be nearer than the next column.
                // Stay in the current row on Left/Right. A free cursor between
                // buttons can still acquire a target in any direction.
                bool inRow=false;
                if (!vertical) {
                    for (int i=0;i<count;i++) {
                        var r=targets[i];
                        if (x>=r.x && x<r.x+r.width && y>=r.y && y<r.y+r.height) {
                            inRow=true;
                            break;
                        }
                    }
                }
                float best=float.MaxValue;
                for (int i=0;i<count;i++) {
                    var r=targets[i];
                    if (inRow && (y<r.y || y>=r.y+r.height)) continue;
                    if (x>=r.x && x<r.x+r.width && y>=r.y && y<r.y+r.height) continue;
                    float dx=r.center.x-x,dy=r.center.y-y;
                    float forward=(vertical ? dy : dx)*sign;
                    if (forward<1) continue;
                    float across=vertical ? Math.Max(0,Math.Abs(dx)-r.width*.5f) :
                        Math.Max(0,Math.Abs(dy)-r.height*.5f);
                    float cost=forward*forward+across*across*5+(vertical ? dx*dx : dy*dy)*.03f;
                    if (cost<best) { best=cost; destination=i; }
                }
            }
            snap=false;
            if (destination<0) return false;
            var target=targets[destination].center;
            return pointer.Position((int)Math.Round((offsetX+target.x)*1279/(UI.screenWidth-1)),
                                    (int)Math.Round((offsetY+target.y)*719/(UI.screenHeight-1)));
        }

        bool Button(Rect rect,string label,bool active=true,bool marked=false)
        {
            if (active) targets[count++]=rect;
            var savedColor=GUI.color;
            if (!active && !marked) GUI.color=new Color(savedColor.r,savedColor.g,savedColor.b,savedColor.a*.44f);
            bool hit=Widgets.ButtonText(rect,label,active:active);
            GUI.color=savedColor;
            if (marked || (active && Mouse.IsOver(rect))) {
                var old=GUI.color;
                GUI.color=marked ? new Color(1,.79f,.39f) : new Color(.8f,.9f,1);
                Widgets.DrawBox(rect,2);
                GUI.color=old;
            }
            return active && hit;
        }

        void Shortcuts(Rect box)
        {
            float w=(box.width-20)/3,h=(box.height-24)/4;
            bool paged=shortcuts.Length>12;
            int span=paged ? 9 : 12;
            int start=span*group;
            for (int i=0;i<span && i+start<shortcuts.Length;i++) {
                var b=shortcuts[i+start];
                var rect=new Rect(i%3*(w+10),box.y+i/3*(h+8),w,h);
                if (Button(rect,shortcutNames[i+start],!b.Worker.Disabled,Find.MainTabsRoot.OpenTab==b)) {
                    Close();
                    b.Worker.InterfaceTryActivate();
                    if (b==MainButtonDefOf.Menu && Find.MainTabsRoot.OpenTab==b)
                        GameInput.FocusFirstButton(b.TabWindow);
                    return;
                }
            }
            if (!paged) return;
            float top=box.y+3*(h+8);
            int groups=(shortcuts.Length+span-1)/span;
            bool prev=Button(new Rect(0,top,w,h),T("←  Назад","←  Previous"),group>0);
            Widgets.Label(new Rect(w+10,top,w,h),(group+1)+" / "+groups);
            bool next=Button(new Rect(2*(w+10),top,w,h),T("Далее  →","Next  →"),group+1<groups);
            if (prev || next) {
                group+=next ? 1 : -1;
                count=0;
                snap=true;
                repeat.Disarm();
            }
        }

        string colonistHint;
        void RefreshHints()
        {
            string Pair(int a,int b) => bindings[a]+" / "+bindings[b];
            hints[0]=T("Правый стик","Right stick");
            hints[1]=T("Левый стик","Left stick");
            hints[2]=T("Зажать левый","Hold left stick");
            hints[3]=bindings[0];
            hints[4]=bindings[3];
            hints[5]=bindings[2]+" / "+bindings[4]+"+"+bindings[2];
            hints[6]=bindings[1]+" / +";
            hints[7]=Pair(4,5);
            colonistHint=T("Поселенцы. Удерживайте ","Colonists. Hold ")+bindings[4]+T(" для команд"," for shortcuts");
            hints[8]=bindings[4]+" + "+bindings[0];
            hints[9]=bindings[4]+" + "+bindings[3];
            hints[10]=Pair(6,7);
            hints[11]=Pair(9,11);
            hints[12]=Pair(10,12);
            hints[13]=bindings[8];
        }

        static readonly string[] hintRu={
            "Курсор. Нажмите для меню","Камера или прокрутка списка","Точное движение курсора",
            "Выбор. Удерживайте для рамки","Приказ или меню действий","Проекты, ввод / боевой режим","Отмена / меню игры",
            null,"Добавить к выделению","Поставить приказ в очередь","Приблизить / отдалить",
            "Повернуть постройку","Быстрее / медленнее","Пауза"
        };
        static readonly string[] hintEn={
            "Cursor. Press for quick access","Move camera or scroll list","Precision cursor",
            "Select. Hold to drag a box","Order or context menu","Architect, type / draft","Back / game menu",
            null,"Add to selection","Queue an order","Zoom in / out",
            "Rotate building","Faster / slower","Pause"
        };

        void Hints(Rect box)
        {
            float w=(box.width-12)*.5f,h=box.height/7;
            var old=GUI.color;
            var text=russian ? hintRu : hintEn;
            for (int i=0;i<hints.Length;i++) {
                int row=i%7;
                float x=(i/7)*(w+12),y=box.y+row*h;
                if (row%2==0) Widgets.DrawBoxSolid(new Rect(x,y,w,h),new Color(.25f,.31f,.38f,.26f));
                Text.Anchor=TextAnchor.MiddleCenter;
                GUI.color=new Color(1f,.84f,.57f);
                Widgets.Label(new Rect(x,y,w*.31f,h),hints[i]);
                GUI.color=old;
                Text.Anchor=TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(x+w*.32f,y,w*.66f,h),text[i] ?? colonistHint);
            }
        }

        void Tuning(Rect box)
        {
            var labels=russian ? fieldsRu : fieldsEn;
            float row=box.height/4,w=box.width;
            for (int i=0;i<4;i++) {
                float y=box.y+row*i;
                int index=draft.Index(i);
                if (i%2==0) Widgets.DrawBoxSolid(new Rect(0,y,w,row),new Color(.25f,.31f,.38f,.26f));
                Text.Anchor=TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(18,y,w*.43f,row),labels[i]);
                Text.Anchor=TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(w*.62f,y,w*.21f,row),values[i]);
                float h=Math.Min(row-10,46),top=y+(row-h)*.5f;
                bool less=Button(new Rect(w*.48f,top,w*.13f,h),"−",index>0);
                bool more=Button(new Rect(w*.84f,top,w*.13f,h),"+",index<6);
                if (less || more) {
                    draft=draft.With(i,index+(more ? 1 : -1));
                    failed=false;
                    Refresh();
                }
            }
        }

        void Bindings(Rect box)
        {
            float w=(box.width-20)/3,h=(box.height-28)/5;
            for (int i=0;i<captions.Length;i++) {
                var rect=new Rect(i%3*(w+10),box.y+i/3*(h+7),w,h);
                if (!Button(rect,captions[i],true,i==selected)) continue;
                if (selected<0) selected=i;
                else {
                    draft=draft.Swap(selected,i);
                    selected=-1;
                    failed=false;
                }
                Refresh();
            }
            Text.Anchor=TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(w+10,box.y+4*(h+7),w*2+10,h),
                T("+  Меню      Правый стик  Быстрый доступ","+  Menu      Right stick  Quick access"));
        }

        public override void DoWindowContents(Rect inRect)
        {
            var oldFont=Text.Font;
            var oldAnchor=Text.Anchor;
            var oldColor=GUI.color;
            try {
                count=0;
                float w=inRect.width,h=inRect.height;
                Text.Font=GameFont.Medium;
                Text.Anchor=TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(0,0,w*.5f,37),T("Быстрый доступ","Quick access"));
                Text.Font=GameFont.Small;
                Text.Anchor=TextAnchor.MiddleRight;
                Widgets.Label(new Rect(w*.45f,0,w*.55f,37),T("L / R   Вкладки     A   Выбор     B   Назад","L / R   Tabs     A   Select     B   Back"));
                Text.Anchor=TextAnchor.MiddleCenter;
                float width=(w-16)/3;
                float tab=(w-32)/5;
                for (int i=0;i<5;i++) {
                    string label=i==0 ? T("Колония","Colony") : i==1 ? T("Управление","Controls") :
                        i==2 ? T("Кнопки","Buttons") : i==3 ? T("Экран","Display") : T("Подсказки","Help");
                    if (Button(new Rect(i*(tab+8),45,tab,42),label,i!=0 || shortcuts.Length>0,i==page)) {
                        ChangePage(i);
                        return;
                    }
                }
                first=count;
                var box=new Rect(0,101,w,h-195);
                if (page==0) Shortcuts(box);
                else if (page==1) Tuning(box);
                else if (page==2) Bindings(box);
                else if (page==3) DrawRates(box);
                else Hints(box);
                Text.Anchor=TextAnchor.MiddleLeft;
                if (failed) GUI.color=new Color(1,.58f,.52f);
                Widgets.Label(new Rect(0,h-88,w,36),feedback);
                GUI.color=oldColor;
                Text.Anchor=TextAnchor.MiddleCenter;
                if ((page==1 || page==2) && Button(new Rect(0,h-44,width,44),T("По умолчанию","Defaults"))) {
                    draft=ControlProfile.Default;
                    selected=-1;
                    failed=false;
                    Refresh();
                }
                if (Button(new Rect(width+8,h-44,width,44),Dirty ? T("Отменить","Cancel") : T("Закрыть","Close"))) {
                    Close();
                    return;
                }
                if ((page is 1 or 2 or 3 || Dirty) && Button(new Rect(2*(width+8),h-44,width,44),
                    ProfileDirty ? T("Сохранить","Save") : T("Применить","Apply"),
                    Dirty && (!ProfileDirty || store.Status!=ProfileStatus.ReadOnly))) {
                    bool changed=ProfileDirty;
                    bool displayChanged=draftFps!=initialFps;
                    bool ok=!changed || store.Save(draft);
                    if (ok && displayChanged) ok=FpsOverlay.Save(draftFps);
                    if (ok) {
                        if (changed) GamePresentation.Log("NX gamepad profile saved");
                        if (initialLimit!=draftLimit) GamePresentation.SelectLimit(draftLimit);
                        Close();
                        ApplyScale();
                    } else { failed=true; Refresh(); }
                }
            } finally {
                GUI.color=oldColor;
                Text.Anchor=oldAnchor;
                Text.Font=oldFont;
            }
        }
    }
}

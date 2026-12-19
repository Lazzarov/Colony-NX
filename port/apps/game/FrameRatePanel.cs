using UnityEngine;
using Verse;

namespace Nx.Game
{
    sealed partial class GamepadWindow
    {
        int initialLimit,draftLimit;
        bool haveRates;
        string[] labels,normal,high;

        void PrepareRates()
        {
            draftLimit=initialLimit=GamePresentation.Limit;
            var rates=GamePresentation.Rates;
            haveRates=rates.At30.Ready || rates.At60.Ready;
            labels=russian
                ? ["Лимит","Кадров/с","Тиков/с","Симуляция","Ожидание рендера"]
                : ["Limit","FPS","Ticks/s","Simulation","Render wait"];
            normal=FormatRates("30 FPS",rates.At30);
            high=FormatRates("60 FPS",rates.At60);
        }

        string[] FormatRates(string label,PlayRates rates)
        {
            if (!rates.Ready) return [label,"—","—","—","—"];
            string unit=T(" мс"," ms");
            return [label,rates.Fps.ToString("F1"),rates.Tps.ToString("F1"),
                    rates.TickMs.ToString("F1")+unit,rates.WaitMs.ToString("F1")+unit];
        }

        void DrawRates(Rect box)
        {
            float y=box.y,w=box.width,h=box.height;
            bool available=MapRates.Adjustable(initialLimit);
            Text.Anchor=TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(0,y,w*.45f,h*.18f),available ?
                T("Ограничение частоты кадров","Frame rate cap") :
                T("Лимит задан при запуске","Frame rate locked at launch"));
            Text.Anchor=TextAnchor.MiddleCenter;
            bool lower=Button(new Rect(w*.46f,y,w*.26f,h*.18f),"30 FPS",available,draftLimit==30);
            bool higher=Button(new Rect(w*.74f,y,w*.26f,h*.18f),"60 FPS",available,draftLimit==60);
            if (available && (lower || higher)) {
                draftLimit=lower ? 30 : 60;
                Refresh();
            }
            Text.Anchor=TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(0,y+.21f*h,w,.15f*h),
                T("Последняя полная минута на этой карте при обычной скорости","Last full minute on this map at normal speed"));
            var old=GUI.color;
            Text.Anchor=TextAnchor.MiddleCenter;
            for (int i=0;i<3;i++) {
                float top=y+(.36f+i*.145f)*h;
                if (i!=1) Widgets.DrawBoxSolid(new Rect(0,top,w,.145f*h),new Color(.25f,.31f,.38f,.26f));
                var row=i==0 ? labels : i==1 ? normal : high;
                for (int col=0;col<5;col++) {
                    if (i==0 || col==0) GUI.color=new Color(1f,.84f,.57f);
                    Widgets.Label(new Rect(col*w/5,top,w/5,.145f*h),row[col]);
                    GUI.color=old;
                }
            }
            Text.Anchor=TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(0,y+.81f*h,w,h*.19f),!haveRates ?
                T("Снимите игру с паузы и оставьте обычную скорость на минуту. Затем откройте эту вкладку снова.",
                  "Play for one minute at normal speed without pausing, then open this tab again.") :
                T("Время указано в среднем за кадр. Замеры сбрасываются при смене карты.",
                  "Times are averages per frame. Changing maps clears these readings."));
        }
    }
}

namespace Nx.Input
{
    // Interpret the mapped Previous action, not the physical L button.
    // An ordinary tap emits one Previous pulse on release. A chord must
    // press Shift before the pointer edge and retain it through mouse-up.
    internal struct OrderChord
    {
        enum Phase { Idle, Pending, Shift, Blocked }
        Phase phase;
        bool blockNext,blockProjects,wasProjects;
        long deadline;

        internal readonly bool Active => phase!=Phase.Idle || blockNext || blockProjects || wasProjects;
        internal readonly bool Shift => phase==Phase.Shift;
        internal bool DraftPressed { get; private set; }

        internal void Update(ref SceneSample frame,bool allowed,bool busy,long now)
        {
            ref readonly var c=ref frame.Routed.Controls;
            bool held=(frame.Held&SceneButtons.L)!=0;
            bool next=(frame.Held&SceneButtons.R)!=0;
            bool projects=(frame.Held&SceneButtons.X)!=0;
            bool edge=projects && !wasProjects;
            wasProjects=projects;
            DraftPressed=false;
            bool click=c.Select!=0 || c.Context!=0 || c.Contacts==1;
            frame.Held&=~SceneButtons.L;
            if (!next) blockNext=false;
            else if (held) blockNext=true;
            if (blockNext) frame.Held&=~SceneButtons.R;
            if (!projects) blockProjects=false;
            if (held && projects) {
                DraftPressed=edge && phase!=Phase.Blocked && !blockProjects && allowed && !busy &&
                    !next && !click && c.Connected!=0 && c.Cancel==0 && c.Contacts==0 &&
                    c.ZoomIn==0 && c.ZoomOut==0 && frame.Routed.Directions==0 &&
                    (frame.Held&SceneButtons.Minus)==0;
                blockProjects=true;
            }
            if (blockProjects) frame.Held&=~SceneButtons.X;
            if (!allowed || c.Connected==0 || c.Cancel!=0 || c.Contacts>1 || next ||
                c.ZoomIn!=0 || c.ZoomOut!=0 || projects || (frame.Held&SceneButtons.Minus)!=0 ||
                frame.Routed.Directions!=0) {
                phase=held ? Phase.Blocked : Phase.Idle;
                return;
            }
            if (!held) {
                if (Shift && busy) return;
                if (phase==Phase.Pending && now<deadline && !busy && !click)
                    frame.Held|=SceneButtons.L;
                phase=Phase.Idle;
                return;
            }
            if (phase==Phase.Idle) {
                phase=busy ? Phase.Blocked : Phase.Pending;
                deadline=now+350;
            }
            if (phase==Phase.Pending && (click || now>=deadline)) phase=Phase.Shift;
        }
    }
}

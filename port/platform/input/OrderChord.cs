namespace Nx.Input
{
    internal struct OrderChord
    {
        enum Phase { Idle, Pending, Shift, Shortcut, Blocked }
        Phase phase;
        bool blockNext,blockProjects,wasProjects,wasDirection,captureDirection;
        long deadline;

        internal readonly bool Active => phase!=Phase.Idle || blockNext || blockProjects || wasProjects || wasDirection;
        internal readonly bool Shift => phase==Phase.Shift;
        internal readonly bool ShowHints(long now) => (Shift || phase==Phase.Shortcut) && now>=deadline;
        internal bool DraftPressed { get; private set; }
        internal bool ColonyPressed { get; private set; }

        internal void Update(ref SceneSample frame,bool allowed,bool busy,long now)
        {
            ref readonly var c=ref frame.Routed.Controls;
            bool held=(frame.Held&SceneButtons.L)!=0;
            bool next=(frame.Held&SceneButtons.R)!=0;
            bool projects=(frame.Held&SceneButtons.X)!=0;
            bool edge=projects && !wasProjects;
            wasProjects=projects;
            DraftPressed=ColonyPressed=false;
            var direction=frame.Routed.Directions;
            bool directionEdge=!wasDirection && direction!=0;
            wasDirection=direction!=0;
            if (!wasDirection) captureDirection=false;
            else if (held) captureDirection=true;
            if (captureDirection) frame.Routed.Directions=0;
            bool click=c.Select!=0 || c.Context!=0 || c.Contacts==1;
            frame.Held&=~SceneButtons.L;
            if (!next) blockNext=false;
            else if (held) blockNext=true;
            if (blockNext) frame.Held&=~SceneButtons.R;
            if (!projects) blockProjects=false;
            if (held && projects) {
                DraftPressed=edge && phase!=Phase.Blocked && !blockProjects && allowed && !busy &&
                    !next && !click && c.Connected!=0 && c.Cancel==0 && c.Contacts==0 &&
                    c.ZoomIn==0 && c.ZoomOut==0 && direction==0 &&
                    (frame.Held&SceneButtons.Minus)==0;
                blockProjects=true;
            }
            if (blockProjects) frame.Held&=~SceneButtons.X;
            if (!allowed || c.Connected==0 || c.Cancel!=0 || c.Contacts>1 || next ||
                c.ZoomIn!=0 || c.ZoomOut!=0 || projects || (frame.Held&SceneButtons.Minus)!=0) {
                phase=held ? Phase.Blocked : Phase.Idle;
                return;
            }
            if (!held) {
                if (Shift && busy) return;
                if (phase==Phase.Pending && now<deadline && !busy && !click && direction==0)
                    frame.Held|=SceneButtons.L;
                phase=Phase.Idle;
                return;
            }
            if (phase==Phase.Idle) {
                phase=busy ? Phase.Blocked : Phase.Pending;
                deadline=now+350;
            }
            if (direction!=0) {
                if (phase==Phase.Blocked || busy || click) {
                    if (!Shift) phase=Phase.Blocked;
                    return;
                }
                phase=Phase.Shortcut;
                if (!directionEdge) return;
                switch (direction) {
                    case DirectionButtons.Up: ColonyPressed=true; break;
                    case DirectionButtons.Down: frame.Held|=SceneButtons.Minus; break;
                    case DirectionButtons.Left: frame.Routed.Directions=DirectionButtons.Down; break;
                    case DirectionButtons.Right: frame.Routed.Directions=DirectionButtons.Up; break;
                }
                return;
            }
            if ((phase==Phase.Pending && (click || now>=deadline)) ||
                (phase==Phase.Shortcut && click)) phase=Phase.Shift;
        }
    }
}

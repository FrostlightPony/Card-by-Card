using System;
using Godot;

namespace CombatStatistics.UI;

internal sealed class ReportTabReorder(Theme theme,Action<int,int> move)
{
    private Button? target;
    private bool before;

    internal static bool BeforeCenter(float x,Rect2 bounds)=>x<bounds.GetCenter().X;
    internal static Rect2 Marker(float x,Rect2 strip)=>new(x-1,strip.Position.Y,3,strip.Size.Y);

    internal void Attach(Button tab)
    {
        tab.MouseDefaultCursorShape=Control.CursorShape.Drag;
        tab.SetDragForwarding(Callable.From<Vector2,Variant>(Start),
            Callable.From<Vector2,Variant,bool>(CanDrop),Callable.From<Vector2,Variant>(Drop));
        tab.Draw+=()=>
        {
            if(target==tab)tab.DrawRect(Marker(before?1:tab.Size.X-2,new Rect2(Vector2.Zero,tab.Size)),ReportPalette.Accent);
        };
        tab.MouseExited+=()=>{if(target==tab)Mark(null,false);};
        tab.GuiInput+=input=>
        {
            if(input is not InputEventKey {Pressed:true,AltPressed:true} key || key.Keycode is not (Key.Left or Key.Right))return;
            tab.AcceptEvent();
            int index=tab.GetIndex();
            move(index,index+(key.Keycode==Key.Left?-1:1));
        };

        Variant Start(Vector2 position)
        {
            var preview=new Button {Text=tab.Text,Theme=theme,MouseFilter=Control.MouseFilterEnum.Ignore};
            preview.TreeExiting+=()=>Mark(null,false);
            tab.SetDragPreview(preview);
            return tab;
        }

        bool CanDrop(Vector2 position,Variant data)
        {
            if(data.VariantType!=Variant.Type.Object || data.AsGodotObject() is not Button source ||
                source.GetParent()!=tab.GetParent() || !tab.IsInsideTree())return false;
            Mark(tab,BeforeCenter(position.X,new Rect2(Vector2.Zero,tab.Size)));
            return true;
        }

        void Drop(Vector2 position,Variant data)
        {
            if(!CanDrop(position,data))return;
            int from=data.As<Button>().GetIndex();
            int slot=tab.GetIndex()+(before?0:1);
            Mark(null,false);
            move(from,slot>from?slot-1:slot);
        }
    }

    private void Mark(Button? next,bool onLeft)
    {
        if(target==next && before==onLeft)return;
        var previous=target;
        target=next;
        before=onLeft;
        if(GodotObject.IsInstanceValid(previous))previous!.QueueRedraw();
        next?.QueueRedraw();
    }
}

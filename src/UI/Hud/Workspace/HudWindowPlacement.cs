using System;
using Godot;

namespace CombatStatistics.UI;

// Coordinates are fractions of the free viewport area so moving to another
// resolution or changing the window's size keeps the header reachable.
internal sealed class HudWindowPlacement(Control window,Control header,Action<float?,float?>? save=null,MouseButton button=MouseButton.Left,
    Func<float>? readZoom=null,Action<float>? saveZoom=null)
{
    private Vector2? offset;
    private Vector2 start,pointer;
    private MouseButton activeButton;
    internal bool Dragging=>offset!=null;
    internal Vector2 Pointer=>pointer;
    internal bool AllowsDocking=>activeButton!=MouseButton.Right && !Godot.Input.IsKeyPressed(Key.Alt);
    internal Func<Control,bool>? OpenSettings;
    internal Func<bool>? CanZoom;
    internal Action<int>? LayerStep;
    internal Action? DragStarted,DragFinished,DragCanceled;
    internal Func<Vector2,Vector2>? Snap;
    internal Func<Vector2,Vector2?>? GroupPosition;
    internal Action<Vector2,Vector2>? Dropped;
    internal Action? Reset;

    internal static HudWindowPlacement BindWindow(Control window,Control header,Action<float?,float?> save,
        Func<float> readZoom,Action<float> saveZoom)
    {
        var placement=new HudWindowPlacement(window,header,save,readZoom:readZoom,saveZoom:saveZoom);
        header.MouseDefaultCursorShape=Control.CursorShape.Move;
        header.GuiInput+=placement.Input;
        window.VisibilityChanged+=()=>{if(!window.IsVisibleInTree())placement.Cancel();};
        // A newly added ranking can already be in the tree when we bind its header.
        var listener=new WindowDragInput {Placement=placement};
        listener.TreeEntered+=()=>window.GetWindow().FocusExited+=placement.Cancel;
        listener.TreeExiting+=()=>window.GetWindow().FocusExited-=placement.Cancel;
        window.AddChild(listener);
        listener.SetProcessInput(true);
        return placement;
    }

    // Receive the right drag before child buttons and scroll containers handle GUI input.
    private sealed partial class WindowDragInput : Node
    {
        // The release build uses csc directly, without Godot's script-method generator.
        private static readonly StringName InputCallback=nameof(_Input);
        internal HudWindowPlacement Placement=null!;
        protected override bool HasGodotClassMethod(in Godot.NativeInterop.godot_string_name method)=>
            method==InputCallback || base.HasGodotClassMethod(method);
        public override void _Input(InputEvent input)=>Placement.WindowInput(input);
    }

    private void WindowInput(InputEvent input)
    {
        if(input is not InputEventMouse || !window.IsVisibleInTree())return;
        if(Dragging)
        {
            if(input is InputEventMouseButton {ButtonIndex:MouseButton.Middle})
            {window.GetViewport().SetInputAsHandled();return;}
            if(input is InputEventMouseButton wheel && wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                if(wheel.Pressed && activeButton==MouseButton.Right)
                    LayerStep?.Invoke(wheel.ButtonIndex==MouseButton.WheelUp?1:-1);
                window.GetViewport().SetInputAsHandled();
                return;
            }
            if(HandleDrag(input,activeButton))window.GetViewport().SetInputAsHandled();
            return;
        }
        if(!Dragging)
        {
            if(input is not InputEventMouseButton {Pressed:true} press || press.ButtonIndex is not (MouseButton.Middle or MouseButton.Right))return;
            var hovered=window.GetViewport().GuiGetHoveredControl();
            if(hovered==null || hovered!=window && !window.IsAncestorOf(hovered))return;
            if(press.ButtonIndex==MouseButton.Middle)
            {
                if(OpenSettings?.Invoke(hovered)==true)window.GetViewport().SetInputAsHandled();
                return;
            }
        }
        if(HandleDrag(input,MouseButton.Right))window.GetViewport().SetInputAsHandled();
    }

    internal void Input(InputEvent input)
    {
        if(readZoom!=null && saveZoom!=null && input is InputEventMouseButton {Pressed:true} wheel &&
            wheel.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
        {
            if(Dragging || CanZoom?.Invoke()==false){header.AcceptEvent();return;}
            float current=Zoom(readZoom());
            float step=wheel.ButtonIndex==MouseButton.WheelUp?.1f:-.1f;
            float next=Zoom(MathF.Round((current+step)*10)/10);
            if(next!=current)saveZoom(next);
            header.AcceptEvent();
            return;
        }
        if(HandleDrag(input,button))header.AcceptEvent();
    }

    private bool HandleDrag(InputEvent input,MouseButton dragButton)
    {
        if(save==null || (Dragging && dragButton!=activeButton))return false;
        if(offset!=null && input is InputEventMouseMotion motion)
        {
            pointer=motion.GlobalPosition;
            return true;
        }
        if(input is not InputEventMouseButton click || click.ButtonIndex!=dragButton)return false;
        pointer=click.GlobalPosition;
        if(click.DoubleClick && click.Pressed && dragButton==MouseButton.Right)
        {Cancel();Reset?.Invoke();save(null,null);}
        else if(click.Pressed)
        {
            activeButton=click.ButtonIndex;
            DragStarted?.Invoke();
            start=window.Position;
            offset=pointer-start;
        }
        else if(offset is {} drag)
        {
            var room=(window.GetViewportRect().Size-window.Size*window.Scale).Max(Vector2.Zero);
            var position=DropPosition(pointer-drag,room);
            offset=null;
            DragFinished?.Invoke();
            if(position.DistanceSquaredTo(start)<16)return true;
            window.Position=position;
            save(room.X>0?position.X/room.X:0,room.Y>0?position.Y/room.Y:0);
            Dropped?.Invoke(pointer,position);
        }
        return true;
    }

    internal void Cancel()
    {
        if(offset==null)return;
        offset=null;
        DragCanceled?.Invoke();
    }
    private Vector2 DropPosition(Vector2 pos,Vector2 room)=>
        (Snap!=null && AllowsDocking?Snap(pos):pos).Clamp(Vector2.Zero,room);

    internal static float Zoom(float value)=>float.IsFinite(value)?Math.Clamp(value,.5f,2f):1f;

    internal static void ScaleToFit(Control window,Vector2 viewport,float targetScale)
    {
        float fit=Math.Min((viewport.X-8)/Math.Max(1,window.Size.X),(viewport.Y-8)/Math.Max(1,window.Size.Y));
        window.Scale=Vector2.One*Math.Max(.001f,Math.Min(targetScale,fit));
    }

    internal void Place(Vector2 viewport,Vector2 initial,float? left,float? top)
    {
        var room=(viewport-window.Size*window.Scale).Max(Vector2.Zero);
        var point=offset is {} drag?DropPosition(pointer-drag,room):GroupPosition?.Invoke(viewport)??
            new Vector2(left is {} x?x*room.X:initial.X,top is {} y?y*room.Y:initial.Y);
        var position=point.Clamp(Vector2.Zero,room);
        if(window.Position!=position)window.Position=position;
    }
}

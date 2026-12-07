package easy
{
    import flash.display.DisplayObject;
    import flash.display.DisplayObjectContainer;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.geom.Point;
    import flash.net.SharedObject;
    import flash.text.TextField;
    import flash.text.TextFieldAutoSize;
    import flash.text.TextFormat;
    import flash.utils.getDefinitionByName;
    import flash.utils.getQualifiedClassName;
    import flash.utils.getTimer;

    /** 诊断版 v2：只做"HUD 挂载"这一件事，把每一步结果写进 SOL */
    public class P extends Sprite
    {
        private var hud:TextField;
        private var src:TextField;
        private var tries:int = 0;
        private var lastTick:int = 0;
        private var done:Boolean = false;

        public function P()
        {
            super();
            var so0:SharedObject = SharedObject.getLocal("easyPotion");
            so0.data.boot = "v2@" + getTimer();
            so0.flush();
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            if (done) return;
            var now:int = getTimer();
            if (now - lastTick < 1000) return;
            lastTick = now;
            if (now < 60000) return;
            if (tries > 10) { done = true; return; }
            tries++;
            var log:String = "T" + tries + ":";
            try
            {
                var lm:Class = getDefinitionByName("com.tencent.morefun.naruto.plugin.ui.layer.LayoutManager") as Class;
                var root:DisplayObjectContainer = lm["singleton"]["stage"] as DisplayObjectContainer;
                if (root == null) { log += "NOSTAGE"; }
                else
                {
                    if (src == null || src.stage == null) src = findStamina(root);
                    if (src == null) log += "NOSRC";
                    else
                    {
                        var f:* = null;
                        try { f = src.getTextFormat(0, 1); } catch (e1:Error) { }
                        var al:String = "?";
                        var fs:String = "?";
                        var fc:String = "?";
                        var ffn:String = "?";
                        if (f != null) { al = String(f.align); fs = String(f.size); fc = String(f.color); ffn = String(f.font); }
                        log += "SRC" + src.text + "|x" + int(src.x) + " y" + int(src.y)
                            + " w" + int(src.width) + " tw" + int(src.textWidth)
                            + " al" + al + " sz" + fs + " c" + fc + " fn" + ffn
                            + " par" + getQualifiedClassName(src.parent)
                            + " ef" + src.embedFonts;
                        if (hud == null) hud = makeHud();
                        if (hud == null) log += "|HUDNULL";
                        else log += "|HUDx" + int(hud.x) + " y" + int(hud.y)
                            + " w" + int(hud.width) + " vis" + hud.visible
                            + " txt" + hud.text + " par" + getQualifiedClassName(hud.parent);
                        if (hud != null && hud.parent != null) done = true;
                    }
                }
            }
            catch (err:Error) { log += "ERR:" + err.message; }
            try
            {
                var so:SharedObject = SharedObject.getLocal("easyPotion");
                so.data.t = log;
                so.flush();
            }
            catch (e2:Error) { }
        }

        private function makeHud():TextField
        {
            if (src == null || src.parent == null) return null;
            var fmt:TextFormat = src.defaultTextFormat;
            if (fmt == null) fmt = src.getTextFormat(0, 1);
            if (fmt == null) fmt = new TextFormat();
            fmt.color = 0x7BFF2D;
            var t:TextField = new TextField();
            t.autoSize = TextFieldAutoSize.LEFT;
            t.defaultTextFormat = fmt;
            t.embedFonts = src.embedFonts;
            t.text = "+9070";
            var f:* = null;
            try { f = src.getTextFormat(0, 1); } catch (e1:Error) { }
            var al:String = f == null ? "left" : String(f.align);
            if (al == "center") t.x = (src.width + src.textWidth) / 2;
            else if (al == "right") t.x = src.width;
            else t.x = src.textWidth;
            t.y = src.y;
            src.parent.addChild(t);
            return t;
        }

        private function findStamina(root:DisplayObjectContainer):TextField
        {
            var q:Array = [root];
            var i:int = 0;
            var best:TextField = null;
            while (i < q.length && q.length < 3000)
            {
                var o:DisplayObject = q[i++] as DisplayObject;
                if (o == null) continue;
                var tf:TextField = o as TextField;
                if (tf != null && tf.text != null && tf.text.indexOf("/") > 0)
                    if (best == null || tf.y < best.y) best = tf;
                var c:DisplayObjectContainer = o as DisplayObjectContainer;
                if (c != null)
                    for (var k:int = 0; k < c.numChildren && q.length < 3000; k++) q.push(c.getChildAt(k));
            }
            return best;
        }
    }
}

package easy
{
    import flash.display.DisplayObject;
    import flash.display.DisplayObjectContainer;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.geom.Point;
    import flash.net.SharedObject;
    import flash.text.TextField;
    import flash.utils.getDefinitionByName;

    /** 探针：延迟 60 秒后遍历显示树，把所有含 "/" 的文本连同全局坐标、尺寸、格式色报进 SOL */
    public class ProbeText extends Sprite
    {
        private var t0:int = 0;
        private var done:Boolean = false;

        public function ProbeText()
        {
            super();
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            if (done) return;
            t0++;
            if (t0 < 60 * 60) return;
            done = true;
            var out:String;
            try
            {
                var lm:Class = getDefinitionByName("com.tencent.morefun.naruto.plugin.ui.layer.LayoutManager") as Class;
                var root:DisplayObjectContainer = lm["singleton"]["stage"] as DisplayObjectContainer;
                if (root == null) { out = "NOSTAGE"; }
                else out = scan(root);
            }
            catch (err:Error) { out = "ERR:" + err.message; }
            try
            {
                var so:SharedObject = SharedObject.getLocal("easyProbe");
                so.data.t = out;
                so.flush();
            }
            catch (err2:Error) { }
            removeEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function scan(root:DisplayObjectContainer):String
        {
            var q:Array = [root];
            var i:int = 0;
            var hits:int = 0;
            var out:String = "";
            while (i < q.length && q.length < 6000)
            {
                var o:DisplayObject = q[i++] as DisplayObject;
                if (o == null) continue;
                var tf:TextField = o as TextField;
                if (tf != null && tf.text != null && tf.text.indexOf("/") >= 0 && hits < 6)
                {
                    var g:Point = tf.localToGlobal(new Point(0, 0));
                    var col:String = "?";
                    var sz:String = "?";
                    try
                    {
                        var f:* = tf.getTextFormat(0, 1);
                        if (f != null) { col = String(f.color); sz = String(f.size); }
                    }
                    catch (e3:Error) { }
                    out = out + "[" + hits + "]" + tf.text + "@" + int(g.x) + "," + int(g.y)
                        + " s" + int(tf.width) + "x" + int(tf.height) + " c" + col + " sz" + sz + ";";
                    hits++;
                }
                var c:DisplayObjectContainer = o as DisplayObjectContainer;
                if (c != null)
                    for (var k:int = 0; k < c.numChildren && q.length < 6000; k++) q.push(c.getChildAt(k));
            }
            return hits == 0 ? "NONE(" + q.length + ")" : out;
        }
    }
}

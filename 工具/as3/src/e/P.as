package e
{
    import flash.display.DisplayObject;
    import flash.display.DisplayObjectContainer;
    import flash.display.Sprite;
    import flash.display.Stage;
    import flash.events.Event;
    import flash.geom.Rectangle;
    import flash.net.SharedObject;
    import flash.text.TextField;
    import flash.text.TextFieldAutoSize;
    import flash.text.TextFormat;
    import flash.utils.getDefinitionByName;
    import flash.utils.getTimer;

    /**
     * 体力药水采集 + HUD（自研）。配额极紧，故：包名 e、类名 P，
     * 且必须与 SWF 的 SymbolClass 绑定名完全一致（e.P），不可单方面改名。
     *
     *   1) 登录后 60 秒再挂背包模型（早挂会让登录请求超时 30001）
     *   2) 每秒最多一次状态写入 SharedObject，交给宿主端解析
     *   3) 在游戏体力文本（形如 300/250）后面追加绿色 "+总量"
     * 增量比对放在宿主端做，AS3 只上报当前数量，省下的配额留给 HUD。
     */
    public class P extends Sprite
    {
        private static const ID_BIG:uint = 10200008;
        private static const ID_MID:uint = 10200009;
        private static const ID_SMALL:uint = 10200010;
        private static const VALUE_BIG:int = 100;
        private static const VALUE_MID:int = 50;
        private static const VALUE_SMALL:int = 10;
        private static const BOOT_DELAY:int = 60000;
        private static const GREEN:uint = 0x7BFF2D;

        private var bag:Object;
        private var last:Object;
        private var so:SharedObject;
        private var lastTick:int = 0;
        private var hud:TextField;
        private var stamina:TextField;
        private var hudMsg:String = "";

        public function P()
        {
            super();
            try
            {
                so = SharedObject.getLocal("easyPotion");
                emit("waiting");
            }
            catch (e1:Error) { }
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            var now:int = getTimer();
            // 严格节流：登录阶段主线程很敏感，任何强制类加载都会拖慢网络回调
            if (now - lastTick < 1000) return;
            lastTick = now;
            // 登录阶段绝不能碰游戏类：getDefinitionByName 会强制初始化核心单例，
            // 实测会让登录请求超时（30001）。等 60 秒后再开始挂载。
            if (now < BOOT_DELAY) return;
            try
            {
                if (!bag)
                {
                    bag = resolveBag();
                    if (bag == null) return;
                    bag.addEventListener("update", onBagUpdate);
                    var items:Object = bag.items;
                    if (items) last = count(items);
                    emit("attached");
                }
            }
            catch (err:Error) { }
        }

        /** 按框架约定寻找背包数据模型；找不到就返回 null，下次再试 */
        private function resolveBag():Object
        {
            try
            {
                var c:Class = getDefinitionByName("bag.utils.BagUtils") as Class;
                if (c != null && c["model"] != null) return c["model"];
            }
            catch (e1:Error) { }
            return null;
        }

        private function count(items:Object):Object
        {
            var c:Object = { big: 0, mid: 0, small: 0 };
            try
            {
                for each (var it:Object in items)
                {
                    if (it == null) continue;
                    var id:uint = uint(it.id);
                    var n:Number = Number(it.num);
                    if (!(n > 0)) continue;
                    if (id == ID_BIG) c.big += n;
                    else if (id == ID_MID) c.mid += n;
                    else if (id == ID_SMALL) c.small += n;
                }
            }
            catch (e:Error) { }
            return c;
        }

        private function onBagUpdate(ev:Object):void
        {
            try
            {
                if (ev != null && ev.newValue) last = count(ev.newValue);
                emit("attached");
            }
            catch (err:Error) { }
        }

        /** 把状态压成一行 ASCII，宿主端直接按字段名取，无需解析 AMF3 */
        private function emit(state:String):void
        {
            var b:int = last ? last.big : 0;
            var m:int = last ? last.mid : 0;
            var sm:int = last ? last.small : 0;
            var tt:int = b * VALUE_BIG + m * VALUE_MID + sm * VALUE_SMALL;
            paintHud(tt);
            so.data.t = "st:" + state + "|bg:" + b + "|md:" + m + "|sm:" + sm +
                        "|tt:" + tt + "|hd:" + hudMsg + "|ts:" + new Date().getTime() + "|ms:" + getTimer();
            so.flush();
        }

        /** 在体力文本（形如 300/250）右侧追加绿色 "+总量"，字体沿用体力文本自身格式 */
        private function paintHud(total:int):void
        {
            try
            {
                if (hud == null)
                {
                    var st:Stage = stage;
                    if (st == null) { hudMsg = "nostage"; return; }
                    var src:TextField = findStamina(st);
                    if (src == null) { hudMsg = "none"; return; }
                    stamina = src;
                    var fmt:TextFormat = src.defaultTextFormat;
                    if (fmt == null) { hudMsg = "nofmt"; return; }
                    fmt.color = GREEN;
                    hud = new TextField();
                    hud.mouseEnabled = false;
                    hud.autoSize = TextFieldAutoSize.LEFT;
                    hud.embedFonts = src.embedFonts;
                    hud.defaultTextFormat = fmt;
                    hud.filters = src.filters;
                    hud.y = src.y;
                    src.parent.addChild(hud);
                    hudMsg = "ok:" + src.text;
                }
                hud.text = "+" + total;
                hud.x = stamina.x + stamina.textWidth;
            }
            catch (e:Error) { hudMsg = "err"; }
        }

        /** 找体力文本：内容严格是"数字/数字"，且位于屏幕左上区域，取最靠上的那个 */
        private function findStamina(st:Stage):TextField
        {
            var q:Array = [st];
            var i:int = 0;
            var best:TextField = null;
            var bestY:Number = 1e9;
            var w:Number = st.stageWidth;
            var h:Number = st.stageHeight;
            while (i < q.length && q.length < 4000)
            {
                var o:DisplayObject = q[i++] as DisplayObject;
                if (o == null) continue;
                var tf:TextField = o as TextField;
                if (tf != null && tf.visible && /^\d+\/\d+$/.test(tf.text))
                {
                    var r:Rectangle = tf.getRect(st);
                    if (r.width > 0 && r.y >= 0 && r.y < h * 0.3 && r.x < w * 0.5 && r.y < bestY)
                    {
                        bestY = r.y;
                        best = tf;
                    }
                }
                var c:DisplayObjectContainer = o as DisplayObjectContainer;
                if (c != null)
                    for (var k:int = 0; k < c.numChildren && q.length < 4000; k++) q.push(c.getChildAt(k));
            }
            return best;
        }
    }
}

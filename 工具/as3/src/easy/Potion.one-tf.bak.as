package easy
{
    import flash.display.DisplayObject;
    import flash.display.DisplayObjectContainer;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.filters.GlowFilter;
    import flash.geom.Point;
    import flash.net.SharedObject;
    import flash.text.TextField;
    import flash.text.TextFieldAutoSize;
    import flash.text.TextFormat;
    import flash.utils.getDefinitionByName;
    import flash.utils.getTimer;

    /**
     * 体力药水采集 + 显示模块（自研）。
     *   1) 登录 60 秒后挂上背包模型的 update 事件
     *   2) 统计三个药水 id 的数量与可恢复总体力
     *   3) 在体力文本（如 300/250）右侧追加绿色 "+总量"
     *   4) 把状态写成一行 ASCII 进 SharedObject 交给宿主端
     * 不修改游戏数据，不发送网络请求。
     */
    public class Potion extends Sprite
    {
        private static const ID_BIG:uint = 10200008;    // 体力药水（大）
        private static const ID_MID:uint = 10200009;    // 体力药水
        private static const ID_SMALL:uint = 10200010;  // 体力药水（小）
        private static const VALUE_BIG:int = 100;
        private static const VALUE_MID:int = 50;
        private static const VALUE_SMALL:int = 10;
        private static const BOOT_DELAY:int = 60000;

        private var bag:Object;
        private var last:Object;
        private var so:SharedObject;
        private var lastBeat:int = 0;
        private var lastTick:int = 0;
        private var hud:TextField;
        private var wf:TextFormat;
        private var stamina:TextField;
        private var seq:int = 0;
        private var gainSeq:int = 0;
        private var gainText:String = "";

        public function Potion()
        {
            super();
            try
            {
                so = SharedObject.getLocal("easyPotion");
                emit("b");
            }
            catch (e:Error) { }
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            var now:int = getTimer();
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
                    if (bag == null)
                    {
                        if (now - lastBeat > 5000) { lastBeat = now; emit("w"); }
                        return;
                    }
                    bag.addEventListener("update", onBagUpdate);
                    if (bag.items) last = count(bag.items);
                    lastBeat = now;
                    emit("a");
                    return;
                }
                if (now - lastBeat > 3000) { lastBeat = now; emit("a"); }
            }
            catch (err:Error)
            {
                try { emit("e"); } catch (e2:Error) { }
            }
        }

        /** 按框架约定寻找背包数据模型；找不到就返回 null，下帧再试 */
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
                if (ev == null || ev.key != "itemsUpdate" || !ev.newValue) return;
                var cur:Object = count(ev.newValue);
                var gains:String = "";
                if (last != null)
                {
                    if (cur.big > last.big) gains += ID_BIG + ":" + (cur.big - last.big);
                    if (cur.mid > last.mid) gains += "," + ID_MID + ":" + (cur.mid - last.mid);
                    if (cur.small > last.small) gains += "," + ID_SMALL + ":" + (cur.small - last.small);
                }
                last = cur;
                if (gains != "")
                {
                    seq++;
                    gainText = gains;
                    gainSeq = seq;
                }
                emit("a");
                so.flush();
            }
            catch (err:Error) { }
        }

        /** 把状态压成一行 ASCII，宿主端按 s:/b:/m:/c:/t:/q:/g: 取字段，无需解析 AMF3 */
        private function emit(state:String):void
        {
            var b:int = last ? last.big : 0;
            var m:int = last ? last.mid : 0;
            var sm:int = last ? last.small : 0;
            var t:int = b * VALUE_BIG + m * VALUE_MID + sm * VALUE_SMALL;
            so.data.t = "s:" + state + "|b:" + b + "|m:" + m + "|c:" + sm +
                        "|t:" + t + "|q:" + gainSeq + "|g:" + gainText;
            so.flush();
            paintHud(t);
        }

        /** 在体力文本右侧显示绿色 "+总量"，黑描边，字体/字号沿用体力文本自身 */
        private function paintHud(total:int):void
        {
            try
            {
                if (hud == null)
                {
                    var lm:Class = getDefinitionByName("com.tencent.morefun.naruto.plugin.ui.layer.LayoutManager") as Class;
                    var root:DisplayObjectContainer = lm["singleton"]["stage"] as DisplayObjectContainer;
                    if (root == null) return;
                    var src:TextField = walk(root, null);
                    if (src == null) return;
                    stamina = src;
                    var fmt:TextFormat = src.defaultTextFormat;
                    if (fmt == null) fmt = new TextFormat();
                    fmt.color = 0x7BFF2D;   // 与游戏内绿色文字同色（截图取样）
                    var t:TextField = new TextField();
                    t.autoSize = TextFieldAutoSize.LEFT;
                    t.defaultTextFormat = fmt;
                    t.embedFonts = src.embedFonts;
                    t.filters = [new GlowFilter(0, 1, 2, 2, 100)];   // 黑色描边
                    // 挂到 stage 顶层，避免被体力条容器的裁切区域剪掉；按累积缩放等比缩小
                    t.scaleX = src.transform.concatenatedMatrix.a;
                    t.scaleY = src.transform.concatenatedMatrix.d;
                    root.addChild(t);
                    wf = new TextFormat();
                    wf.color = 0xFFFFFF;   // "+" 用白色
                    hud = t;
                }
                hud.text = "+" + total;
                hud.setTextFormat(wf, 0, 1);
                var end:Point = stamina.localToGlobal(
                    new Point((stamina.width + stamina.textWidth) / 2, stamina.y));
                hud.x = end.x;
                hud.y = end.y + 2 / hud.scaleY;
            }
            catch (e:Error) { }
        }

        /** 找体力文本：内容是"数字/数字"，取屏幕上最靠上的那个 */
        private function walk(c:DisplayObjectContainer, best:TextField):TextField
        {
            for (var i:int = 0; i < c.numChildren; i++)
            {
                var o:DisplayObject = c.getChildAt(i);
                var tf:TextField = o as TextField;
                if (tf != null && tf.text != null && tf.text.indexOf("/") > 0)
                    if (best == null || tf.y < best.y) best = tf;
                var cc:DisplayObjectContainer = o as DisplayObjectContainer;
                if (cc != null) best = walk(cc, best);
            }
            return best;
        }
    }
}

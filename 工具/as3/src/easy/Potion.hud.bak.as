package easy
{
    import flash.display.DisplayObject;
    import flash.display.DisplayObjectContainer;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.net.SharedObject;
    import flash.utils.getDefinitionByName;
    import flash.text.TextField;
    import flash.text.TextFormat;
    import flash.text.TextFieldAutoSize;
    import flash.utils.getQualifiedClassName;
    import flash.utils.getTimer;

    /**
     * 体力药水采集模块（自研）。
     * 只做三件事：
     *   1) 等待登录后出现的背包模型，挂上它的 update 事件
     *   2) 统计三个药水 id 的数量，算出可恢复总体力
     *   3) 把当前数量、总体力、以及本次新增数量写进 SharedObject 交给宿主端
     * 不修改游戏任何数据，不发送任何网络请求。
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
                emit("boot");
            }
            catch (e:Error) { }
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            var now:int = getTimer();
            // 严格节流：登录阶段主线程很敏感，任何强制类加载都可能拖慢网络回调
            if (now - lastTick < 1000) return;
            lastTick = now;
            // 登录阶段绝不能碰游戏类：getDefinitionByName 会强制初始化核心单例，
            // 实测会让登录请求超时（30001）。等 60 秒后再开始挂载。
            if (now < BOOT_DELAY)
            {
                if (now - lastBeat > 5000)
                {
                    lastBeat = now;
                    emit("boot:" + Math.round(now / 1000));
                }
                return;
            }
            try
            {
                if (!bag)
                {
                    bag = resolveBag();
                    if (bag == null)
                    {
                        if (now - lastBeat > 5000)
                        {
                            lastBeat = now;
                            emit("waiting");
                        }
                        return;
                    }
                    bag.addEventListener("update", onBagUpdate);
                    var items:Object = bag.items;
                    if (items)
                    {
                        last = count(items);
                        if (last != null) emit("attached");
                    }
                    lastBeat = now;
                    emit("attached");
                    return;
                }
                if (now - lastBeat > 3000)
                {
                    lastBeat = now;
                    emit("alive");
                }
            }
            catch (err:Error)
            {
                try { emit("error"); } catch (e2:Error) { }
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
            try
            {
                var app:Class = getDefinitionByName("base.ApplicationData") as Class;
                if (app != null)
                {
                    var m:Object = app["singleton"].getModel("bag.BagModel");
                    if (m != null) return m;
                }
            }
            catch (e2:Error) { }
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
                var gains:Array = [];
                if (last != null)
                {
                    if (cur.big > last.big) gains.push([ID_BIG, cur.big - last.big]);
                    if (cur.mid > last.mid) gains.push([ID_MID, cur.mid - last.mid]);
                    if (cur.small > last.small) gains.push([ID_SMALL, cur.small - last.small]);
                }
                last = cur;
                if (gains.length > 0)
                {
                    seq++;
                    gainText = "";
                    for (var g:int = 0; g < gains.length; g++)
                        gainText += (g > 0 ? "," : "") + gains[g][0] + ":" + gains[g][1];
                    gainSeq = seq;
                }
                if (last != null) emit("attached");
                so.flush();
            }
            catch (err:Error) { }
        }

        /** 把状态压成一行 ASCII，宿主端直接按 STATE:/BIG:/... 取字段，无需解析 AMF3 */
        private function emit(state:String):void
        {
            var b:int = last ? last.big : 0;
            var m:int = last ? last.mid : 0;
            var sm:int = last ? last.small : 0;
            var qq:String = "";
            so.data.t = "st:" + state + "|bg:" + b + "|md:" + m + "|sm:" + sm +
                        "|tt:" + (b * VALUE_BIG + m * VALUE_MID + sm * VALUE_SMALL) +
                        "|qq:" + qq + "|sq:" + gainSeq + "|gn:" + gainText +
                        "|ts:" + new Date().getTime() + "|ms:" + getTimer();
            so.flush();
            paintHud(b * VALUE_BIG + m * VALUE_MID + sm * VALUE_SMALL);
        }

        /** 在体力显示（形如 300/250）右侧追加绿色 "+总量"，字体沿用体力文本自身格式 */
        private function paintHud(total:int):void
        {
            try
            {
                if (hud == null)
                {
                    var layout:Class = getDefinitionByName("com.tencent.morefun.naruto.plugin.ui.layer.LayoutManager") as Class;
                    var root:DisplayObjectContainer = layout["singleton"]["stage"] as DisplayObjectContainer;
                    if (root == null) return;
                    var src:TextField = findStamina(root);
                    if (src == null) return;
                    stamina = src;
                    var fmt:TextFormat = src.defaultTextFormat;
                    if (fmt == null) fmt = new TextFormat();
                    fmt.color = 0x7BFF2D;   // 与游戏内绿色文字同色（截图取样）
                    hud = new TextField();
                    hud.mouseEnabled = false;
                    hud.autoSize = TextFieldAutoSize.LEFT;
                    hud.defaultTextFormat = fmt;
                    hud.y = src.y;
                    src.parent.addChild(hud);
                }
                hud.text = "+" + total;
                hud.x = stamina.x + stamina.textWidth;
            }
            catch (e:Error) { }
        }

        /** 找体力文本：内容是"数字/数字"，取屏幕上最靠上的那个 */
        private function findStamina(root:DisplayObjectContainer):TextField
        {
            var q:Array = [root];
            var i:int = 0;
            var best:TextField = null;
            var bestY:Number = 1e9;
            while (i < q.length && q.length < 3000)
            {
                var o:DisplayObject = q[i++] as DisplayObject;
                if (o == null) continue;
                var tf:TextField = o as TextField;
                if (tf != null && tf.text != null && tf.text.indexOf("/") > 0 && tf.y < bestY)
                {
                    bestY = tf.y; best = tf;
                }
                var c:DisplayObjectContainer = o as DisplayObjectContainer;
                if (c != null)
                    for (var k:int = 0; k < c.numChildren && q.length < 3000; k++) q.push(c.getChildAt(k));
            }
            return best;
        }

    }
}

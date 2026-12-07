package easy
{
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.net.SharedObject;
    import flash.utils.describeType;
    import flash.utils.getDefinitionByName;
    import flash.utils.getTimer;

    /**
     * 体力药水采集模块（自研）。
     *
     * 只做一件事：把三种体力药水的数量与可恢复总体力写进 SharedObject，
     * 交给宿主进程解析显示（显示在启动器的内嵌侧栏里，不再画在游戏画面上）。
     *
     *   · 登录 60 秒后再挂背包模型：早挂会让 getDefinitionByName 强制初始化
     *     游戏核心单例，实测导致登录请求超时（30001）
     *   · 每秒一行 ASCII，字段用 s:/bg:/md:/sm:/tt: 前缀，宿主端直接取，无需解析 AMF3
     *   · 只读游戏数据，不改游戏逻辑，不发网络请求
     */
    public class Potion extends Sprite
    {
        private static const ID_BIG:uint = 10200008;
        private static const ID_MID:uint = 10200009;
        private static const ID_SMALL:uint = 10200010;

        private var bag:Object;
        private var last:Object;
        private var so:SharedObject;
        private var lastTick:int = 0;

        public function Potion()
        {
            super();
            try { so = SharedObject.getLocal("easyPotion"); } catch (e0:Error) { }
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            var now:int = getTimer();
            if (now - lastTick < 1000) return;
            lastTick = now;
            if (now < 60000) { emit("boot"); return; }
            try
            {
                if (!bag)
                {
                    bag = resolveBag();
                    if (bag == null) { emit("waiting"); return; }
                    bag.addEventListener("update", onBagUpdate);
                    var items:Object = bag.items;
                    if (items) last = count(items);
                    reportMeta();
                }
                // 刚挂上时背包可能还没填数据（seen=0），继续每秒重读，直到读到条目为止
                if (last == null || last.seen == 0)
                {
                    var again:Object = bag.items;
                    if (again) last = count(again);
                    if (last == null || last.seen == 0) { emit("empty"); return; }
                }
                emit("attached");
            }
            catch (err:Error) { }
        }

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

        /** 一次性上报：三个即药物品的图标 URL 与名称（供宿主端取原图、核对叫法） */
        private function reportMeta():void
        {
            var sb:String = "";
            try
            {
                var C:Class = getDefinitionByName("bag.utils.BagUtils") as Class;
                var ids:Array = [10200008, 10200009, 10200010];
                for (var i:int = 0; i < ids.length; i++)
                {
                    var id:int = ids[i];
                    var u:String = "";
                    var n:String = "";
                    try { if (C != null) u = C["getItemResUrl"](id); } catch (e1:Error) { }
                    try { if (C != null) n = C["getItemName"](id); } catch (e2:Error) { }
                    if (u == null) u = "";
                    if (n == null) n = "";
                    sb += "id" + id + "|u=" + u + "|n=" + n + ";";
                }
            }
            catch (e:Error) { sb = "metaerr:" + e.message; }
            // 顺便把背包里这三类物品自身的字段名与名字报出来（决定"大/小"该贴在哪个 id 上）
            try
            {
                if (bag != null && bag.items != null)
                {
                    var seen:int = 0;
                    for each (var it:Object in bag.items)
                    {
                        if (it == null) continue;
                        var iid:uint = uint(it.id);
                        if (iid != 10200008 && iid != 10200009 && iid != 10200010) continue;
                        var nm:String = "";
                        try { nm = String(it.name); } catch (n1:Error) { }
                        if (nm == "" || nm == "null") { try { nm = String(it.itemName); } catch (n2:Error) { } }
                        if (nm == "" || nm == "null") { try { nm = String(it.title); } catch (n3:Error) { } }
                        if (nm == "") nm = "?";
                        var shape:String = "";
                        try
                        {
                            var x:XML = describeType(it);
                            shape = String(x.@name);
                            var vars:XMLList = x.variable.@name;
                            var acc:XMLList = x.accessor.@name;
                            var k:int = 0;
                            for (var a:int = 0; a < vars.length() && k < 12; a++) { shape += "," + String(vars[a]); k++; }
                            for (var b2:int = 0; b2 < acc.length() && k < 20; b2++) { shape += "," + String(acc[b2]); k++; }
                        }
                        catch (sx:Error) { }
                        sb += "bag" + iid + "|name=" + nm + "|shape=" + shape + ";";
                        if (++seen >= 3) break;
                    }
                    if (seen == 0) sb += "bag:no-match;";
                }
            }
            catch (e4:Error) { sb += "bagErr:" + e4.message + ";"; }

            try { so.data.meta = sb; so.flush(); } catch (e3:Error) { }
        }

        private function count(items:Object):Object
        {
            var c:Object = { big: 0, mid: 0, small: 0, seen: 0, sample: "" };
            try
            {
                for each (var it:Object in items)
                {
                    if (it == null) continue;
                    c.seen++;
                    if (c.seen <= 6) c.sample += uint(it.id) + "x" + Number(it.num) + ",";
                    var id:uint = uint(it.id);
                    var n:Number = Number(it.num);
                    if (!(n > 0)) continue;
                    if (id == ID_BIG) c.big += n;
                    else if (id == ID_MID) c.mid += n;
                    else if (id == ID_SMALL) c.small += n;
                }
            }
            catch (e:Error) { c.sample += "EX:" + e.message; }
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

        private function emit(state:String):void
        {
            var b:int = last ? last.big : 0;
            var m:int = last ? last.mid : 0;
            var sm:int = last ? last.small : 0;
            try
            {
                so.data.t = "st:" + state + "|bg:" + b + "|md:" + m + "|sm:" + sm +
                            "|tt:" + (b * 100 + m * 50 + sm * 10) +
                            "|seen:" + (last ? last.seen : -1) +
                            "|sp:" + (last ? last.sample : "") +
                            "|ms:" + getTimer() + "|ts:" + new Date().getTime();
                so.flush();
            }
            catch (e:Error) { }
        }
    }
}

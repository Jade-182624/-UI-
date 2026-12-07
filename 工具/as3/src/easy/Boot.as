package easy
{
    import flash.display.Loader;
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.events.IOErrorEvent;
    import flash.events.SecurityErrorEvent;
    import flash.net.SharedObject;
    import flash.net.URLLoader;
    import flash.net.URLLoaderDataFormat;
    import flash.net.URLRequest;
    import flash.system.ApplicationDomain;
    import flash.system.LoaderContext;

    /**
     * 引导器：体积必须极小（塞进等长的 entry.swf 配额里）。
     * 职责只有一件——从宿主进程内嵌的本地服务取功能模块，装进当前域。
     *
     * 端口约定：宿主从 8787 起挑空闲端口，这里按同一段逐个尝试（本机拒绝连接是瞬时的）。
     * 取不到就静默失败，绝不影响游戏本身。
     */
    public class Boot extends Sprite
    {
        private static const PORT_FROM:int = 8787;
        private static const PORT_COUNT:int = 12;
        private static const MODULE:String = "/potion.swf";

        private var so:SharedObject;
        private var idx:int = 0;
        private var tries:int;

        public function Boot()
        {
            super();
            try
            {
                so = SharedObject.getLocal("easyPotion");
                so.data.t = "st:boot|b:0|m:0|c:0|t:0|q:0|g:";
                so.data.port = 0;
                so.flush();
            }
            catch (e0:Error) { }
            tryOne(0);
        }

        private function tryOne(i:int):void
        {
            if (i >= PORT_COUNT) { report("nosrv"); return; }
            idx = PORT_FROM + i;
            tries = i;
            var u:URLLoader = new URLLoader();
            u.dataFormat = URLLoaderDataFormat.BINARY;
            u.addEventListener(Event.COMPLETE, onComplete);
            u.addEventListener(IOErrorEvent.IO_ERROR, onIo);
            u.addEventListener(SecurityErrorEvent.SECURITY_ERROR, onSec);
            // 带随机参数避开 WinINET 缓存，改完模块按 F5 就生效
            var url:String = "http://127.0.0.1:" + idx + MODULE + "?v=" + new Date().getTime();
            try { u.load(new URLRequest(url)); }
            catch (e1:Error) { tryOne(i + 1); }
        }

        private function onIo(e:IOErrorEvent):void { tryOne(tries + 1); }
        private function onSec(e:SecurityErrorEvent):void { tryOne(tries + 1); }

        private function onComplete(e:Event):void
        {
            var data:* = (e.target as URLLoader).data;
            if (data == null || data.length < 8) { report("empty"); return; }
            // 把命中端口告诉模块，模块据此去读自己的配置
            try { so.data.port = idx; so.flush(); } catch (e3:Error) { }
            var l:Loader = new Loader();
            l.contentLoaderInfo.addEventListener(Event.COMPLETE, function (ev:Event):void { report("loaded" + idx); });
            l.contentLoaderInfo.addEventListener(IOErrorEvent.IO_ERROR, function (ev:IOErrorEvent):void { report("loaderr"); });
            try { l.loadBytes(data, new LoaderContext(false, ApplicationDomain.currentDomain)); }
            catch (e2:Error) { report("lbthrow"); }
            addChild(l);
        }

        private function report(s:String):void
        {
            try
            {
                so.data.t = "st:" + s + "|b:0|m:0|c:0|t:0|q:0|g:";
                if (s.indexOf("loaded") == 0) so.data.port = idx;
                so.flush();
            }
            catch (e:Error) { }
        }
    }
}

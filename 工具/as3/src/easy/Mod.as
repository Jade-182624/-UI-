package easy
{
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.net.SharedObject;
    import flash.net.URLRequest;
    import flash.net.URLLoader;
    import flash.utils.getTimer;

    /**
     * 实验模块：证明「本地 HTTP 取来的 SWF 能真正执行」。
     * 证据有两条：① 写 SOL ② 向本地服务回打一个 /hit 请求（服务端日志可见）。
     */
    public class Mod extends Sprite
    {
        public function Mod()
        {
            super();
            try
            {
                var so:SharedObject = SharedObject.getLocal("easyPotion");
                so.data.t = "st:modloaded|b:1|m:2|c:3|t:0|q:0|g:";
                so.flush();
            }
            catch (e:Error) { }
            try { new URLLoader().load(new URLRequest("http://127.0.0.1:8787/hit?from=module&ms=" + getTimer())); }
            catch (e2:Error) { }
        }
    }
}

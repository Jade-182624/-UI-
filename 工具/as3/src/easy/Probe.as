package easy
{
    import flash.display.Sprite;
    import flash.net.SharedObject;
    import flash.net.URLLoader;
    import flash.net.URLRequest;
    import flash.system.System;
    import flash.utils.getTimer;

    /**
     * 通道探针：证明我们自研的 AS3 能进入游戏并执行。
     * 用三条互不依赖的通道留下痕迹，便于判定究竟是"没执行"还是"某条通道被域限制"：
     *   1) 剪贴板 —— 不受本地存储策略影响
     *   2) SharedObject —— 受域存储策略影响
     * 不读取任何游戏数据，不修改任何游戏状态。
     */
    public class Probe extends Sprite
    {
        private static var alive:Boolean = false;

        public function Probe()
        {
            super();
            var t:int = getTimer();
            try { System.setClipboard("EASY-PROBE-CLIP|" + t); } catch (e1:Error) { }
            try
            {
                var so:SharedObject = SharedObject.getLocal("easyProbe");
                so.data.mark = "EASY-PROBE-A2";
                so.data.stamp = new Date().toTimeString();
                so.data.ms = t;
                so.flush();
            }
            catch (e2:Error) { }
            // 第四条：https 内容写入 secure SOL（普通 SOL 可能被直接拒绝）
            try
            {
                var so4:SharedObject = SharedObject.getLocal("easyProbeSecure", "/", true);
                so4.data.mark = "EASY-PROBE-SECURE";
                so4.data.ms = t;
                so4.flush();
            }
            catch (e4:Error) { }
            // 第三条：写到根 localPath，用于区分"域存储被拒"与"代码没执行"
            try
            {
                var so3:SharedObject = SharedObject.getLocal("easyProbe", "/");
                so3.data.mark = "EASY-PROBE-ROOT";
                so3.data.ms = t;
                so3.flush();
            }
            catch (e3:Error) { }
            // 第五条（决定性判据）：发出带标记的请求，宿主端能直接在网络层看到
            try
            {
                var ldr:URLLoader = new URLLoader();
                ldr.load(new URLRequest("/probe-marker-A3B7-" + t));   // 相对路径：自动落在 SWF 自身域，避免跨域被拒
            }
            catch (e5:Error) { }
            alive = true;
        }

        public static function isAlive():Boolean { return alive; }
    }
}

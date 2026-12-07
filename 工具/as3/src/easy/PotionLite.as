package easy
{
    import flash.display.Sprite;
    import flash.events.Event;
    import flash.net.SharedObject;
    import flash.utils.getTimer;

    /** 对照版：保留 ENTER_FRAME 与 SOL 写入，但完全不碰游戏类，用于隔离 getDefinitionByName 的影响 */
    public class PotionLite extends Sprite
    {
        private var so:SharedObject;
        private var tick:int;
        private var last:int;

        public function PotionLite()
        {
            super();
            try
            {
                so = SharedObject.getLocal("easyPotion");
                so.data.t = "STATE:lite-boot|TICK:0";
                so.flush();
            }
            catch (e:Error) { }
            addEventListener(Event.ENTER_FRAME, onFrame);
        }

        private function onFrame(e:Event):void
        {
            var now:int = getTimer();
            if (now - last < 1000) return;
            last = now;
            tick++;
            try
            {
                so.data.t = "STATE:lite|TICK:" + tick + "|TS:" + new Date().getTime();
                so.flush();
            }
            catch (err:Error) { }
        }
    }
}

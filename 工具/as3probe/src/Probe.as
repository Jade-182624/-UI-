package {
    import flash.display.Sprite;
    import flash.external.ExternalInterface;
    public class Probe extends Sprite {
        public function Probe() {
            if (ExternalInterface.available) {
                ExternalInterface.addCallback("easyProbePing", ping);
            }
        }
        private function ping():String { return "pong"; }
    }
}

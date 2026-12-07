package easy
{
    import flash.display.Sprite;
    import flash.net.SharedObject;

    /** 极简探针：构造时写一次 SOL 就什么都不做，用于隔离"注入机制"与"业务代码" */
    public class ProbeMin extends Sprite
    {
        public function ProbeMin()
        {
            super();
            try
            {
                var so:SharedObject = SharedObject.getLocal("easyMin");
                so.data.t = "ok";
                so.flush();
            }
            catch (e:Error) { }
        }
    }
}

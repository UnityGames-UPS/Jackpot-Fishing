internal class CoinBlastAnimPool : GenericObjectPool<CoinBlastView>
{
  internal static CoinBlastAnimPool Instance;

  internal override void Start()
  {
    base.Start();
    Instance = this;
  }
}

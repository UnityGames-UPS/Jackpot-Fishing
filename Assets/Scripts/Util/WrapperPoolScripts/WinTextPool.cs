// "+amount" win text: on the fish that died, and at our gun rig (RewardEffectsManager).
internal class WinTextPool : GenericObjectPool<WinTextPopup>
{
  internal static WinTextPool Instance;

  internal override void Start()
  {
    Instance = this;
    base.Start();
  }
}

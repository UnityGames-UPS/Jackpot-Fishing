using System.Runtime.InteropServices;
using UnityEngine;

// C# side of the JS bridge (CustomJsLib.jslib): messages to the host page and the visibility listener.
internal class JSFunctCalls : MonoBehaviour
{
  [DllImport("__Internal")] private static extern void SendPostMessage(string message);
  [DllImport("__Internal")] private static extern void RegisterVisibilityChangeListener(string gameObjectName);

  internal void SendCustomMessage(string message)
  {
#if UNITY_WEBGL && !UNITY_EDITOR
    SendPostMessage(message);
#endif
  }

  internal void RegisterVisibilityListener(string gameObjectName)
  {
#if UNITY_WEBGL && !UNITY_EDITOR
    GameLog.Info(LogCategory.Lifecycle, $"Registering visibility change listener on '{gameObjectName}'");
    RegisterVisibilityChangeListener(gameObjectName);
#else
    GameLog.Info(LogCategory.Lifecycle, "Visibility listener not registered (editor mode)");
#endif
  }
}

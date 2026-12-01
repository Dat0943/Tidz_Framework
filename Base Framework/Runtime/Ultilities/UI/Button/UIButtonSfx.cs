using Tidz.Inspector;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Tidz
{
    public class UIButtonSfx : MonoBehaviour, IPointerDownHandler
    {
        [Title("Config")]
        [SerializeField] AudioConfig _sfxOverride;

        void IPointerDownHandler.OnPointerDown(PointerEventData eventData)
        {
            if (_sfxOverride != null)
                AudioManager.Play(_sfxOverride);
            else
                AudioManager.Play(FactorySfx.click);
        }
    }
}

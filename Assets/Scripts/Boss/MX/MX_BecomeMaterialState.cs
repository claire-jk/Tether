using UnityEngine;

namespace Tether.Boss
{
    public class MX_BecomeMaterialState : MonoBehaviour
    {
        [SerializeField] private MX_BecomeMaterial becomeMaterial;

        public string StateName => "MX_BecomeMaterial";
        public bool IsActive => becomeMaterial != null && becomeMaterial.IsActive;

        private void Awake()
        {
            if (becomeMaterial == null)
            {
                becomeMaterial = GetComponent<MX_BecomeMaterial>() ?? GetComponentInParent<MX_BecomeMaterial>();
            }
        }

        public void EnterState() => becomeMaterial?.StartBecomeMaterial();
        public void ExitState() => becomeMaterial?.StopBecomeMaterial();
    }
}
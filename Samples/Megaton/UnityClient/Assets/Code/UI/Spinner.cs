using UnityEngine;
using UnityEngine.UIElements;

namespace Game.UnityClient.UI
{
    /// <summary>A charge ring that spins a quarter arc round and round, while something is on its way.</summary>
    [UxmlElement]
    public partial class Spinner : ChargeRing
    {
        public Spinner()
        {
            Progress  = 0.25f;
            LineWidth = 0.1f;
            schedule.Execute(Spin).Every(16);
        }

        void Spin()
        {
            if (GameUi.IsDisplayedInHierarchy(this))
                style.rotate = new Rotate(new Angle(Mathf.Repeat(Time.time, 1f) * 360f));
        }
    }
}

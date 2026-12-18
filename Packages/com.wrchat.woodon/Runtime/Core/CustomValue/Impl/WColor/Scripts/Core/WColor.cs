using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace WRC.Woodon
{
	[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
	public class WColor : WEventPublisher
	{
		[Header("_" + nameof(WColor))]
		[SerializeField] private MeshRenderer[] targetMeshRenderers;
		[SerializeField] private Image[] targetImages;
		[field: SerializeField] public Color DefaultColor { get; private set; }

		[Header("_" + nameof(WColor) + " - Options")]
		[SerializeField] private bool useSync;

		[UdonSynced, FieldChangeCallback(nameof(SyncedValue))] private Color _syncedValue;
		public Color SyncedValue
		{
			get => _syncedValue;
			private set
			{
				_syncedValue = value;

				if (useSync)
					SetValue(_syncedValue, isReciever: true);
			}
		}

		private Color _value;
		public Color Value
		{
			get => _value;
			private set
			{
				_value = value;
				OnValueChange();
			}
		}

		private void OnValueChange()
		{
			WDebugLog(nameof(OnValueChange));

			foreach (MeshRenderer target in targetMeshRenderers)
				target.material.color = _value;

			foreach (Image target in targetImages)
				target.color = _value;

			SendEvents();
		}

		// 동기화 값을 한 번이라도 받았는지 여부
		// (FieldChangeCallback 은 값이 바뀔 때만 불리므로 OnDeserialization 에서 기록)
		protected bool HasReceivedSyncedValue { get; private set; } = false;

		// 하위 클래스에서 override 할 때는 base.OnDeserialization() 을 꼭 호출할 것
		public override void OnDeserialization()
		{
			HasReceivedSyncedValue = true;
		}

		private void Start()
		{
			Init();
		}

		private void Init()
		{
			// 이미 받은 값이 있으면, 마스터라도 기본색으로 바꾸지 않고 받은 값을 그대로 보여줌
			if (useSync && HasReceivedSyncedValue)
			{
				Value = SyncedValue;
			}
			else if (Networking.IsMaster)
			{
				Value = DefaultColor;
				RequestSerialization();
			}
			else
			{
				OnValueChange();
			}
		}

		public void SetValue(Color newValue, bool isReciever = false)
		{
			if (isReciever == false)
			{
				if (useSync && SyncedValue != newValue)
				{
					SetOwner();
					SyncedValue = newValue;
					RequestSerialization();

					return;
				}
			}

			Value = newValue;
		}
	}
}
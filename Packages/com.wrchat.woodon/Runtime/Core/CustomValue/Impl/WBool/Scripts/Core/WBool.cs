using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace WRC.Woodon
{
	[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
	public class WBool : WEventPublisher
	{
		[Header("_" + nameof(WBool))]
		[SerializeField] protected bool defaultValue;
		[SerializeField] private bool useSync = true;

		[UdonSynced, FieldChangeCallback(nameof(SyncedValue))] private bool _syncedValue;
		public bool SyncedValue
		{
			get => _syncedValue;
			private set
			{
				_syncedValue = value;

				if (useSync)
					SetValue(_syncedValue, isReciever: true);
			}
		}

		private bool _value;
		public bool Value
		{
			get => _value;
			private set
			{
				_value = value;
				OnValueChange();
			}
		}

		// 동기화 값을 한 번이라도 받았는지 여부
		// 받은 값이 기본값과 같을 수도 있어서 SyncedValue 로는 판단할 수 없음
		// (FieldChangeCallback 은 값이 바뀔 때만 불리므로 OnDeserialization 에서 기록)
		protected bool HasReceivedSyncedValue { get; private set; } = false;

		// 하위 클래스에서 override 할 때는 base.OnDeserialization() 을 꼭 호출할 것
		public override void OnDeserialization()
		{
			HasReceivedSyncedValue = true;
		}

		protected virtual void Start()
		{
			Init();
		}

		protected virtual void Init()
		{
			WDebugLog($"{nameof(Init)}");

			if (useSync)
			{
				if (Networking.IsMaster && ShouldWriteDefault())
					SetValue(defaultValue);
			}
			else
			{
				SetValue(defaultValue);
			}

			OnValueChange();
		}

		// 동기화 사용 시, 마스터가 Init 에서 기본값을 써도 되는지
		// 이미 받은 값이 있거나 다른 플레이어가 소유 중이면, 그 값이 이미 정해진 것이므로 덮어쓰지 않음
		// (Start 가 늦게 도는 객체, 값을 받은 뒤 마스터가 된 경우)
		protected virtual bool ShouldWriteDefault()
		{
			if (HasReceivedSyncedValue)
				return false;

			if (IsOwner() == false)
				return false;

			return true;
		}

		protected virtual void OnValueChange()
		{
			WDebugLog($"{nameof(OnValueChange)}");

			SendEvents();

			if (Value == true)
				SendEvents(WBoolEvent.OnTrue);
			else
				SendEvents(WBoolEvent.OnFalse);
		}

		public virtual void SetValue(bool newValue, bool isReciever = false)
		{
			WDebugLog($"{nameof(SetValue)}({newValue})");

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

		[ContextMenu(nameof(ToggleValue))]
		public virtual void ToggleValue() => SetValue(!Value);

		[ContextMenu(nameof(SetValueTrue))]
		public void SetValueTrue() => SetValue(true);

		[ContextMenu(nameof(SetValueFalse))]
		public void SetValueFalse() => SetValue(false);

		[ContextMenu(nameof(ResetValue))]
		public void ResetValue() => SetValue(defaultValue);
	}
}

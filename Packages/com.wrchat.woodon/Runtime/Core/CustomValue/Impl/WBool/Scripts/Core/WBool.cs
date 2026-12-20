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

		// 동기화 값이 이미 정해졌는지 여부 (받았거나, 이 클라이언트가 직접 썼거나)
		// 받은 값이 기본값과 같을 수도 있어서 SyncedValue 로는 판단할 수 없음
		// (FieldChangeCallback 은 값이 바뀔 때만 불리므로 OnDeserialization 과 SetValue 에서 기록)
		public bool HasSyncedValue { get; private set; } = false;

		// Init 의 기본값 쓰기 한 번만 '이미 정해진 값' 으로 치지 않기 위한 표시. SetValue 가 시작할 때 읽고 바로 끔
		// (인자를 늘리면 SetValue 를 override 한 하위 클래스가 컴파일되지 않아서 필드로 둠)
		private bool _isWritingDefault = false;

		// 하위 클래스에서 override 할 때는 base.OnDeserialization() 을 꼭 호출할 것
		public override void OnDeserialization()
		{
			HasSyncedValue = true;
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
				{
					// Init 의 기본값 쓰기는 '이미 정해진 값' 으로 치지 않음 (Start 가 더 늦은 다른 컴포넌트가 초기값을 쓸 수 있게)
					_isWritingDefault = true;
					SetValue(defaultValue);
					_isWritingDefault = false;
				}
			}
			else
			{
				SetValue(defaultValue);
			}

			OnValueChange();
		}

		// 동기화 사용 시, 마스터가 Init 에서 기본값을 써도 되는지
		// 동기화 값이 이미 정해졌거나 (받았거나 직접 썼거나) 다른 플레이어가 소유 중이면, 덮어쓰지 않음
		// (Start 가 늦게 도는 객체, 값을 받은 뒤 마스터가 된 경우)
		protected virtual bool ShouldWriteDefault()
		{
			if (HasSyncedValue)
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
			bool isWritingDefault = _isWritingDefault;
			_isWritingDefault = false;

			WDebugLog($"{nameof(SetValue)}({newValue})");

			if (isReciever == false)
			{
				if (useSync && (isWritingDefault == false))
					HasSyncedValue = true;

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

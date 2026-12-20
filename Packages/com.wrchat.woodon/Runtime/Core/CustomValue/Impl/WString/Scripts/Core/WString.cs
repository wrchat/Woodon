using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using static WRC.Woodon.WUtil;

namespace WRC.Woodon
{
	[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
	public class WString : WEventPublisher
	{
		[field: Header("_" + nameof(WString))]
		[field: SerializeField, TextArea(3, 10)] public string DefaultString { get; protected set; } = string.Empty;

		[field: Header("_" + nameof(WString) + " - Options")]
		[SerializeField] private bool useDefault = true;
		[SerializeField] private bool useDefaultWhenEmpty = true;
		[SerializeField] private bool useSync;
		[SerializeField] private bool onlyDigit;
		[SerializeField] private int lengthLimit = 2147483647;

		[UdonSynced, FieldChangeCallback(nameof(SyncedValue))] private string _syncedValue = string.Empty;
		public string SyncedValue
		{
			get => _syncedValue;
			private set
			{
				_syncedValue = value;

				if (useSync)
					SetValue(_syncedValue, isReceiver: true);
			}
		}

		private string _value = string.Empty;
		public string Value
		{
			get => _value;
			private set
			{
				string origin = _value;
				_value = value;
				OnValueChange(origin, _value);
			}
		}

		protected virtual void OnValueChange(string origin, string cur)
		{
			WDebugLog($"{nameof(OnValueChange)} : {origin} -> {cur}", WLogType.CommonImportant);
			SendEvents();
		}

		// 동기화 값이 이미 정해졌는지 여부 (받았거나, 이 클라이언트가 직접 썼거나)
		// 받은 값이 빈 문자열일 수도 있어서 SyncedValue 로는 판단할 수 없음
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

		private void Start()
		{
			Init();
		}

		protected virtual void Init()
		{
			WDebugLog($"{nameof(Init)}");

			if (useSync)
			{
				if (Networking.IsMaster)
				{
					if (useDefault && ShouldWriteDefault())
					{
						// Init 의 기본값 쓰기는 '이미 정해진 값' 으로 치지 않음 (Start 가 더 늦은 다른 컴포넌트가 초기값을 쓸 수 있게)
						_isWritingDefault = true;
						SetValue(DefaultString);
						_isWritingDefault = false;
					}
				}
			}
			else
			{
				if (useDefault)
					SetValue(DefaultString);
			}

			OnValueChange(string.Empty, Value);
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

		public void SetValue(string newValue, bool isReceiver = false)
		{
			bool isWritingDefault = _isWritingDefault;
			_isWritingDefault = false;

			if (IsValidText(newValue) == false)
			{
				WDebugLog($"{nameof(SetValue)}: 유효하지 않은 문자열입니다. ({newValue})", WLogType.Warning);
				return;
			}

			if (isReceiver == false)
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

		public void ResetValue()
		{
			SetValue(DefaultString);
		}

		public string GetFormatString()
		{
			string formatString = Value;

			if ((formatString == string.Empty) || (formatString.Length == 0))
				if (useDefaultWhenEmpty)
					formatString = DefaultString;

			return formatString;
		}

		public bool IsValidText(string targetText)
		{
			if (onlyDigit && (IsDigit(targetText) == false))
				return false;

			if (targetText.Length > lengthLimit)
				return false;

			return true;
		}
	}
}
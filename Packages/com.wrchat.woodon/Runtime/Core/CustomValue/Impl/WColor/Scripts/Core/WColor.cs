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

			ApplyColor(_value);
			SendEvents();
		}

		private void ApplyColor(Color color)
		{
			foreach (MeshRenderer target in targetMeshRenderers)
				target.material.color = color;

			foreach (Image target in targetImages)
				target.color = color;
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

			// 받은 값이 처음 값과 같으면 FieldChangeCallback 이 불리지 않으므로,
			// 화면에 임시로 칠한 기본색을 받은 값으로 다시 칠함
			if (useSync)
				ApplyColor(_value);
		}

		private void Start()
		{
			Init();
		}

		private void Init()
		{
			if (useSync)
			{
				// 새 인스턴스의 첫 마스터만 기본색을 동기화 값에 실제로 쓰고 직렬화
				if (Networking.IsMaster && ShouldWriteDefault())
				{
					// Init 의 기본값 쓰기는 '이미 정해진 값' 으로 치지 않음 (Start 가 더 늦은 다른 컴포넌트가 초기값을 쓸 수 있게)
					_isWritingDefault = true;
					SetValue(DefaultColor);
					_isWritingDefault = false;
				}
				else if (HasSyncedValue)
				{
					// 받은 값은 FieldChangeCallback 으로 Value 에 이미 들어와 있으므로 그대로 표시
					OnValueChange();
				}
				else
				{
					// 아직 받지 못했으면 Value 와 동기화 값은 그대로 두고, 화면에만 기본색을 표시
					// 값을 받으면 FieldChangeCallback 이나 OnDeserialization 에서 받은 값으로 다시 칠함
					ApplyColor(DefaultColor);
					SendEvents();
				}
			}
			else
			{
				SetValue(DefaultColor);
			}
		}

		// 동기화 사용 시, 마스터가 Init 에서 기본색을 써도 되는지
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

		public void SetValue(Color newValue, bool isReciever = false)
		{
			bool isWritingDefault = _isWritingDefault;
			_isWritingDefault = false;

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
	}
}
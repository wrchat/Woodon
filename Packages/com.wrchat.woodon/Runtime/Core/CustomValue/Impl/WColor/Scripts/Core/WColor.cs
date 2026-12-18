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

		// 동기화 값이 이미 정해졌는지 여부 (받았거나, 이 클라이언트가 직접 썼거나)
		// 받은 값이 기본값과 같을 수도 있어서 SyncedValue 로는 판단할 수 없음
		// (FieldChangeCallback 은 값이 바뀔 때만 불리므로 OnDeserialization 과 SetValue 에서 기록)
		public bool HasSyncedValue { get; private set; } = false;

		// 하위 클래스에서 override 할 때는 base.OnDeserialization() 을 꼭 호출할 것
		public override void OnDeserialization()
		{
			HasSyncedValue = true;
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
					SetValue(DefaultColor, countAsSet: false);
				}
				else
				{
					// 받은 값이 있으면 FieldChangeCallback 으로 Value 에 이미 들어와 있으므로 그대로 표시
					// 아직 받지 못했으면 받는 순간 FieldChangeCallback 으로 갱신됨
					OnValueChange();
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

		public void SetValue(Color newValue, bool isReciever = false, bool countAsSet = true)
		{
			if (isReciever == false)
			{
				if (useSync && countAsSet)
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
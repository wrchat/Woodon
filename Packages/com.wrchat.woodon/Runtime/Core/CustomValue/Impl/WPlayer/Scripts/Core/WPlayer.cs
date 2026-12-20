using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace WRC.Woodon
{
	[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
	public class WPlayer : WEventPublisher
	{
		[Header("_" + nameof(WPlayer))]
		[SerializeField] protected string autoTargetName = "-";

		[UdonSynced, FieldChangeCallback(nameof(TargetPlayerID))] private int _targetPlayerID = NONE_INT;
		public int TargetPlayerID
		{
			get => _targetPlayerID;
			set
			{
				int origin = _targetPlayerID;
				_targetPlayerID = value;
				OnTargetPlayerChanged(DataChangeStateUtil.GetChangeState(origin, value));
			}
		}

		protected virtual void OnTargetPlayerChanged(DataChangeState changeState)
		{
			if (DataChangeStateUtil.IsDataChanged(changeState))
				SendEvents();
		}

		[field: Header("_" + nameof(WPlayer) + " - Options")]
		[field: SerializeField] public bool UseNone { get; private set; } = true;

		// ---- ---- ---- ----
	
		public bool IsTargetPlayer(VRCPlayerApi targetPlayer = null)
		{
			if (targetPlayer == null)
				targetPlayer = Networking.LocalPlayer;
			
			return targetPlayer.playerId == TargetPlayerID;
		}

		public VRCPlayerApi GetTargetPlayerAPI() => VRCPlayerApi.GetPlayerById(TargetPlayerID);

		public void SetTarget(int id)
		{
			bool isWritingDefault = _isWritingDefault;
			_isWritingDefault = false;

			WDebugLog($"{nameof(SetTarget)} : {id}");

			SetOwner();
			if (isWritingDefault == false)
				HasSyncedValue = true;

			TargetPlayerID = id;
			RequestSerialization();
		}

		public void SetTargetPlayerLocalPlayer() => SetTarget(Networking.LocalPlayer.playerId);
		public void SetTargetPlayerNone() => SetTarget(NONE_INT);

		public void ToggleLocalPlayer()
		{
			if (IsTargetPlayer(Networking.LocalPlayer))
				SetTargetPlayerNone();
			else
				SetTargetPlayerLocalPlayer();
		}

		public virtual void ResetTargetPlayer() => SetTarget(UseNone ? NONE_INT : Networking.LocalPlayer.playerId);

		// ---- ---- ---- ----

		// 동기화 값이 이미 정해졌는지 여부 (받았거나, 이 클라이언트가 직접 썼거나)
		// 받은 대상이 NONE_INT 일 수도 있어서 TargetPlayerID 로는 판단할 수 없음
		// (FieldChangeCallback 은 값이 바뀔 때만 불리므로 OnDeserialization 과 SetTarget 에서 기록)
		public bool HasSyncedValue { get; private set; } = false;

		// Init 의 기본값 쓰기 한 번만 '이미 정해진 값' 으로 치지 않기 위한 표시. SetTarget 이 시작할 때 읽고 바로 끔
		// (ResetTargetPlayer 를 override 한 하위 클래스가 Init 에서도 그대로 불리도록 필드로 둠)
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

		private void Init()
		{
			if (Networking.IsMaster && ShouldWriteDefault())
			{
				// Init 의 기본값 쓰기는 '이미 정해진 값' 으로 치지 않음 (Start 가 더 늦은 다른 컴포넌트가 초기값을 쓸 수 있게)
				_isWritingDefault = true;
				ResetTargetPlayer();
				_isWritingDefault = false;
			}
		}

		// 마스터가 Init 에서 대상을 초기화해도 되는지
		// 대상이 이미 정해졌거나 (받았거나 직접 썼거나) 다른 플레이어가 소유 중이면, 지우지 않음
		// (Start 가 늦게 도는 객체, 값을 받은 뒤 마스터가 된 경우)
		protected virtual bool ShouldWriteDefault()
		{
			if (HasSyncedValue)
				return false;

			if (IsOwner() == false)
				return false;

			return true;
		}

		public override void OnPlayerJoined(VRCPlayerApi player)
		{
			// [TS] Upper로 비교 - KarmoDDrine 2025.11.24
			string autoTargetName = this.autoTargetName.Trim().ToUpper();
			string playerName = player.displayName.ToUpper();
			bool isAutoTarget = (playerName == autoTargetName) || playerName.Contains(autoTargetName);
			if (IsOwner() && isAutoTarget)
			{
				SetTarget(player.playerId);
			}
		}

		public override void OnPlayerLeft(VRCPlayerApi player)
		{
			if (IsOwner() && (player.playerId == TargetPlayerID))
			{
				ResetTargetPlayer();
			}
		}
	}
}
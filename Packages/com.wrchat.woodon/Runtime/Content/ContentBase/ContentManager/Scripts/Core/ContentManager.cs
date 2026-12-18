using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;
using VRC.SDKBase;
using VRC.Udon;

namespace WRC.Woodon
{
	public enum ContentMode
	{
		Main, // 메인 컨텐츠
		Sub, // 서브 컨텐츠
	}

	/// <summary>
	/// 상속 받는 경우, 해당 클래스에도 DefaultExecutionOrder 어트리뷰트를 달아줘야 함.
	/// </summary>
	[DefaultExecutionOrder(-10000)]
	[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
	public class ContentManager : WEventPublisher
	{
		[Header("_" + nameof(ContentManager))]
		[SerializeField] protected WJson contentData;
		[SerializeField] protected WInt contentStateWInt = null;
		[field: SerializeField] public ContentMode ContentMode { get; private set; } = ContentMode.Main;
	
		public int ContentState
		{
			get => contentData.GetData(nameof(ContentState), defaultContentState);
			private set => contentData.SetData(nameof(ContentState), value);
		}
		[SerializeField] private int defaultContentState = 0;
		[SerializeField] protected int contentStateMax = 1;

		public WSeat[] Seats { get; private set; } = new WSeat[0];
		[SerializeField] private Transform seatParent = null;
		[SerializeField] private SeatDataOption[] seatDataOptions = new SeatDataOption[0];

		protected virtual void Start()
		{
			Init();
			UpdateContent();
		}

		protected virtual void Init()
		{
			WDebugLog($"{nameof(Init)}");

			Transform seatParent = this.seatParent == null ? transform : this.seatParent;
			Seats = seatParent.GetComponentsInChildren<WSeat>();
			contentData.RegisterListener(this, nameof(OnContentDataChanged), WJsonEvent.OnDeserialization);

			for (int i = 0; i < Seats.Length; i++)
				Seats[i].Init(this, i);

			if (Networking.IsMaster && ShouldInitData())
			{
				InitData();
			}
		}

		// 마스터가 Init 에서 InitData 로 초기 데이터를 쓰고 직렬화해도 되는지
		// contentData 가 이미 정해졌거나 (받았거나 직접 썼거나) 다른 플레이어가 소유 중이면, 진행 중인 데이터가 있으므로 덮어쓰지 않음
		// (Start 가 늦게 도는 객체, 값을 받은 뒤 마스터가 된 경우)
		protected virtual bool ShouldInitData()
		{
			if (contentData.HasSyncedValue)
				return false;

			if (IsOwner(contentData.gameObject) == false)
				return false;

			return true;
		}

		protected virtual void InitData()
		{
			ContentState = defaultContentState;
			contentData.SerializeData();
		}

		public virtual void UpdateContent()
		{
			// WDebugLog($"{nameof(UpdateStuff)}");

			foreach (WSeat seat in Seats)
				seat.UpdateSeat();
		}

		public virtual void OnSeatUpdate() { }

		public virtual void OnContentDataChanged()
		{
			WDebugLog($"{nameof(OnContentDataChanged)}");

			if (contentData.HasDataChanged(nameof(ContentState), out int originState, out int curState))
				OnContentStateChange(DataChangeStateUtil.GetChangeState(originState, curState));
		}

		public SeatDataOption GetSeatDataOption(string dataName)
		{
			foreach (SeatDataOption option in seatDataOptions)
				if (option.Name == dataName)
					return option;

			WDebugLog($"Not Found DataOption: {dataName}", WLogType.Error);
			return null;
		}

		protected virtual void OnContentStateChange(DataChangeState changeState)
		{
			WDebugLog($"{nameof(OnContentStateChange)}, {nameof(changeState)} = {changeState.ToFriendlyString()}");
			if (contentStateWInt != null)
				contentStateWInt.SetValue(ContentState);
			UpdateContent();
			SendEvents();
		}

		public bool IsContentState(int contentState) => ContentState == contentState;
		public bool IsContentState(Enum contentState) => ContentState == Convert.ToInt32(contentState);

		public void SetContentState(int newContentState)
		{
			ContentState = (newContentState + contentStateMax) % contentStateMax;
			contentData.SerializeData();
		}
		public void SetContentState(Enum newContentState) => SetContentState(Convert.ToInt32(newContentState));
		public void SetContentStateNext() => SetContentState(ContentState + 1);
		public void SetContentStatePrev() => SetContentState(ContentState - 1);

		public virtual void OnSeatTargetChanged(WSeat changedSeat)
		{
			// 중복 제거 (한 플레이어가 한 번에 하나의 자리에만 등록 가능하도록)
			{
				foreach (WSeat seat in Seats)
				{
					if (seat == changedSeat)
						continue;

					if (seat.IsTargetPlayer() && seat.TargetPlayerID == changedSeat.TargetPlayerID)
						seat.SetTargetPlayerNone();
				}
			}
		}

		public bool TryGetLocalPlayerSeat(out WSeat localPlayerSeat)
		{
			localPlayerSeat = GetLocalPlayerSeat();
			return localPlayerSeat != null;
		}

		public WSeat GetLocalPlayerSeat()
		{
			foreach (WSeat seat in Seats)
				if (seat.IsTargetPlayer())
					return seat;
			return null;
		}

		public virtual string GetContentStateString()
		{
			return ContentState.ToString();
		}
	}
}
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

namespace WRC.Woodon
{
	[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
	public class WGun : WPickup
	{
		[Header("_" + nameof(WGun))]
		[SerializeField] private WInt curAmmo;

		[SerializeField] private AudioSource audioSource;
		[SerializeField] private AudioClip shootSFX;
		[SerializeField] private AudioClip noneSFX;
		[SerializeField] private AudioClip reloadSFX;

		[SerializeField] private Animator[] animators;
		[SerializeField] private ParticleSystem[] particles;
		[SerializeField] private GameObject reloadButton;

		[Header("_" + nameof(WGun) + "Options")]
		[SerializeField] private int maxAmmo;
		[SerializeField] private bool autoReload;
		[SerializeField] private float hapticDuration = .1f;
		[SerializeField] private float hapticAmplitude = .5f;
		[SerializeField] private float hapticFrequency = .5f;

		[SerializeField] private bool sendEventWhenLocalPlayerIsGunOwner;
		[SerializeField] private bool pcCanReloadByKeyR;
		// Timer가 동작 중일 때는 아무런 조작도 할 수 없도록
		[SerializeField] private Timer reloadCooltime;

		private ShootingManager shootingManager;

		protected override void Init()
		{
			base.Init();

			shootingManager = GameObject.Find(nameof(ShootingManager)).GetComponent<ShootingManager>();

			curAmmo.SetMinMaxValue(0, maxAmmo, shouldRecalculate: false);

			if (Networking.IsMaster && ShouldResetAmmo())
				curAmmo.SetValue(maxAmmo);

			reloadButton.SetActive((autoReload == false) && (maxAmmo != 0));
		}

		// 마스터가 Init 에서 탄약을 가득 채워도 되는지
		// curAmmo 를 이미 받았거나 다른 플레이어가 소유 중이면, 남은 탄약이 이미 정해진 것이므로 덮어쓰지 않음
		// (Start 가 늦게 도는 객체, 값을 받은 뒤 마스터가 된 경우)
		protected virtual bool ShouldResetAmmo()
		{
			if (curAmmo.HasReceivedSyncedValue)
				return false;

			if (IsOwner(curAmmo.gameObject) == false)
				return false;

			return true;
		}

		private bool _canInteract;
		public bool CanInteract
		{
			get => _canInteract;
			set
			{
				_canInteract = value;

				if ((_canInteract == false) && IsHolding())
					Drop();

				// gunObject.pickupable = _canInteract;
			}
		}

		protected override void Update()
		{
			base.Update();
		
			if (reloadCooltime.IsTimerStopped == false)
				return;

			if (pcCanReloadByKeyR)
				if (Input.GetKeyDown(KeyCode.E))
					if (IsHolding())
						Reload();

			if (IsHolding())
				if (autoReload && (curAmmo.Value == 0))
					Reload();
		}

		private void OnParticleCollision(GameObject other)
		{
			if (sendEventWhenLocalPlayerIsGunOwner && (IsHolding() == false))
				return;

			shootingManager.Ahh(other);
		}

		public void TryBBang()
		{
			if (IsHolding())
			{
				if (reloadCooltime.IsTimerStopped == false)
					return;

				if (maxAmmo != 0)
				{
					if (curAmmo.Value <= 0)
					{
						SendCustomNetworkEvent(NetworkEventTarget.All, nameof(BBangFailed));
						return;
					}

					SetOwner();
					curAmmo.DecreaseValue();
					RequestSerialization();
				}

				Networking.LocalPlayer.PlayHapticEventInHand(GetLocalPlayerGripHand(), hapticDuration, hapticAmplitude,
					hapticFrequency);
				SendCustomNetworkEvent(NetworkEventTarget.All, nameof(BBang));
			}
		}

		public void Reload()
		{
			if (maxAmmo == 0)
				return;

			if (reloadCooltime.IsTimerStopped == false)
				return;

			// if (LocalPlayerHolding())
			{
				if (curAmmo.Value == maxAmmo)
					return;

				curAmmo.SetValue(maxAmmo);

				SendCustomNetworkEvent(NetworkEventTarget.All, nameof(ReloadSFX));

				reloadCooltime.StartTimer();
			}
		}

		public void BBang()
		{
			audioSource.PlayOneShot(shootSFX);

			foreach (ParticleSystem particle in particles)
				particle.Play();

			foreach (Animator animator in animators)
				animator.SetTrigger("BBANG");
		}

		public void BBangFailed()
		{
			audioSource.PlayOneShot(noneSFX);
		}

		public void ReloadSFX()
		{
			audioSource.PlayOneShot(reloadSFX);
		}

		public void MoveTo(Vector3 position)
		{
			if (IsHolding())
			{
				Drop();
				transform.position = position;
			}
		}
	}
}
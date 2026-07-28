using System;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace SARAAM1_Mod
{
	//Basically the same code as the in-game's SARH missile,
	//only difference is that it can change targets based on it's owner

	public class AASARHSeeker : MissileSeeker
	{
		[SerializeField]
		private float lockPersistence = 2f;

		[SerializeField]
		private float tangibleDelay = 1.5f;

		[SerializeField]
		private float armDelay = 2f;

		[SerializeField]
		private float guidanceDelay = 0f;

		[SerializeField]
		private float selfDestructAtSpeed = 200f;

		[SerializeField]
		private float seekerAngle = 40f;

		[SerializeField]
		private float targetReaquireTime = 4f;

		[SerializeField]
		private float maxLead = 4f;

		private RadarParams radarParams;

		[Range(0f, 1f)]
		[SerializeField]
		private float jamTolerance = 0.6f;

		private Radar radarSource;

		private Transform radarSourcePoint;

		private Transform targetTransform;

		private Aircraft ownerAircraft;

		private GlobalPosition knownPos;

		private Vector3 knownVel;

		private Vector3 knownVelPrev;

		private Vector3 knownAccel;

		private float lastTrackingCheck;

		private float timeWithoutTrack;

		private float topSpeed;

		private float trackingStrength;

		private float jamAccumulation;

		private bool isJammed;

		private bool guidance;

		private Unit detectorUnit;

		private float reaquireTime = 4f;

		private bool lostTarget;


		public override void Initialize(Unit target, GlobalPosition aimpoint)
		{
			missile = gameObject.GetComponent<Missile>();
			ownerAircraft = missile.owner.GetComponent<Aircraft>();

			reaquireTime = targetReaquireTime;

			Unit unit = null;
			if (missile.owner != null && missile.owner.radar != null && missile.owner.radar is Radar)
			{
				unit = missile.owner.radar.GetAttachedUnit();
			}
			topSpeed = missile.GetWeaponInfo().maxSpeed;

			if (unit != null)
			{

				radarSource = unit.radar as Radar;
				missile.radar = radarSource;
				radarParams = radarSource.RadarParameters;
				detectorUnit = missile.owner;

				if (radarSource != null)
				{
					radarSourcePoint = radarSource.GetScanPoint();
					detectorUnit = radarSource.GetAttachedUnit();
				}

				missile.onJam += SARHSeeker_OnJam;
				targetUnit = target;

				if (target is IRadarReturn)
				{
					target.onAddRadarChaff += SARHSeeker_OnChaff;
				}

				GlobalPosition globalPosition;

				if (targetUnit != null && missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(targetUnit, out globalPosition))
				{
					knownPos = globalPosition;
					missile.SetAimpoint(knownPos, Vector3.zero);
				}

				lastTrackingCheck = Time.timeSinceLevelLoad;
				targetTransform = (target?.GetRandomPart());

				if (guidanceDelay > 0f)
				{
					knownPos = missile.GlobalPosition() + missile.transform.forward * 10000f;
					missile.SetAimpoint(knownPos, Vector3.zero);
				}

				missile.DeployFins();
				this.StartSlowUpdateDelayed(1f, new Action(SlowChecks), default(CancellationToken));
				return;
			}


		}

		private void UpdateTarget()
        {

			Unit newTarget = GetOwnerTarget();

			if(newTarget == targetUnit)
            {
				return;
            }

			if (targetUnit is IRadarReturn)
				targetUnit.onAddRadarChaff -= SARHSeeker_OnChaff;

			targetUnit = newTarget;

			if (targetUnit == null)
			{
				targetTransform = null;
				missile.SetTarget(null);
				return;
			}

			targetTransform = targetUnit.GetRandomPart();

			if (targetUnit is IRadarReturn)
				targetUnit.onAddRadarChaff += SARHSeeker_OnChaff;

			missile.SetTarget(targetUnit);

			knownPos = targetUnit.GlobalPosition();

			if (targetUnit.rb != null)
				knownVel = targetUnit.rb.velocity;

			knownAccel = Vector3.zero;
			knownVelPrev = knownVel;

			timeWithoutTrack = 0f;
			jamAccumulation = 0f;

		}


		Unit GetOwnerTarget()
        {
			if (ownerAircraft == null || ownerAircraft.radar == null)
				return null;


			if (ownerAircraft.radar is Radar && ownerAircraft.radar.detectedTargets.Count > 0 && ownerAircraft.radar.activated)
			{
				//This checks if the target is within the radar's cone
				foreach(Unit target in ownerAircraft.radar.detectedTargets)
                {
					if (target == ownerAircraft.weaponManager.GetTargetList()[0])
					{
						return ownerAircraft.weaponManager.GetTargetList()[0];
                    }
                }

				return null;
			}
			else
				return null;

        }


		public override GlobalPosition GetEvasionPoint()
		{
			if (missile.radar != null)
			{
				return missile.radar.GetScanPoint().GlobalPosition();
			}
			return missile.GlobalPosition();
		}

		
		public override string GetSeekerType()
		{
			return "SARH";
		}

		private void SlowChecks()
		{
			if (missile.disabled)
			{
				return;
			}
			if (!missile.IsTangible() && missile.timeSinceSpawn > tangibleDelay)
			{
				missile.SetTangible(true);
				if (radarSource != null)
				{
					missile.RpcAssignRadar(radarSource.GetAttachedUnit());
				}
			}
			if (!missile.EngineOn() && missile.IsArmed() && (missile.LosingGround() || missile.MissedTarget() || missile.speed < selfDestructAtSpeed))
			{
				lostTarget = true;
			}
		}

		private void SARHSeeker_OnJam(Unit.JamEventArgs e)
		{
			if (Vector3.Angle(e.jammingUnit.GlobalPosition() - missile.GlobalPosition(), missile.transform.forward) > seekerAngle)
			{
				return;
			}
			jamAccumulation += e.jamAmount / Mathf.Max(jamTolerance, 0.1f);
			missile.RecordDamage(e.jammingUnit.persistentID, 0.01f);
		}


		private void SARHSeeker_OnChaff(RadarChaff source)
		{
			if (missile.targetID.NotValid)
			{
				return;
			}
			if (missile.seekerMode != Missile.SeekerMode.activeLock)
			{
				return;
			}
			float targetDistance = FastMath.Distance(base.transform.position, targetUnit.transform.position);
			float num = RangeCoef(targetDistance);
			Vector3 lhs = FastMath.NormalizedDirection(base.transform.position, targetUnit.transform.position);
			Vector3 rhs = FastMath.NormalizedDirection(source.transform.position, targetUnit.transform.position);
			float num2 = Mathf.Clamp01(1f - Mathf.Abs(Vector3.Dot(lhs, rhs)));
			float num3 = num * num2 / (1f + jamTolerance);
			jamAccumulation += num3;
			Debug.Log(string.Format("Target chaff angle: {0:F2}, range coeff: {1:F2}, dazzle: {2:F2} jam: {3:F2} success {4}", new object[]
			{
			num2,
			num,
			num3,
			jamAccumulation,
			jamAccumulation > jamTolerance
			}));
		}


		private float RangeCoef(float targetDistance)
		{
			float maxRange = radarParams.maxRange;
			float num = targetDistance / maxRange;
			return Mathf.Clamp01(1f - num);
		}


		private float GetTrackingStrength(Unit targetUnit)
		{
			if (Time.timeSinceLevelLoad - lastTrackingCheck < 0.2f)
			{
				return trackingStrength;
			}
			lastTrackingCheck = Time.timeSinceLevelLoad;
			if (!(targetUnit == null))
			{
				IRadarReturn radarReturn = targetUnit as IRadarReturn;
				if (radarReturn != null)
				{
					GlobalPosition globalPosition = radarSourcePoint.GlobalPosition();
					GlobalPosition globalPosition2 = targetUnit.GlobalPosition();
					Vector3 vector = globalPosition2 - globalPosition;
					vector.y = 0f;
					float num = FastMath.Distance(globalPosition, globalPosition2);
					float magnitude = vector.magnitude;
					float num2 = Mathf.Sqrt(12742000f * globalPosition.y);
					float num3 = Mathf.Sqrt(12742000f * globalPosition2.y);
					if (num2 + num3 <= num || !TargetCalc.LineOfSight(radarSourcePoint, targetUnit.transform, 10f))
					{
						trackingStrength = 0f;
						missile.SetTarget(null);
						return 0f;
					}
					isJammed = (jamAccumulation > jamTolerance || radarSource.IsJammed());
					if (isJammed || radarSource == null || radarSourcePoint == null || detectorUnit == null || detectorUnit.disabled)
					{
						trackingStrength = 0f;
						return 0f;
					}
					float num4 = 0f;
					if (magnitude < num2 && globalPosition2.y < globalPosition.y * (1f - magnitude / num2))
					{
						float num5 = num * targetUnit.radarAlt / (globalPosition.y - globalPosition2.y);
						num4 += Mathf.Min(num, 1000f) / num5;
					}
					num4 += targetUnit.maxRadius * targetUnit.maxRadius * 2f / (targetUnit.radarAlt * targetUnit.radarAlt);
					trackingStrength = radarReturn.GetRadarReturn(radarSourcePoint.position, null, missile, num, num4, radarParams, false);
					return trackingStrength;
				}
			}
			trackingStrength = 0f;
			return 0f;
		}


		private void SearchMode()
		{
			if (missile.seekerMode != Missile.SeekerMode.activeSearch)
			{
				missile.NetworkseekerMode = Missile.SeekerMode.activeSearch;
			}
			if (timeWithoutTrack > lockPersistence)
			{
				targetTransform = null;
				missile.SetTarget(null);
				missile.onJam -= SARHSeeker_OnJam;
				return;
			}
			timeWithoutTrack += Time.fixedDeltaTime;
			knownPos += knownVel * Time.fixedDeltaTime;
			knownAccel = Vector3.zero;
		}


		private void LockedMode()
		{
			if (missile.seekerMode != Missile.SeekerMode.activeLock)
			{
				missile.NetworkseekerMode = Missile.SeekerMode.activeLock;
			}
			knownPos = targetTransform.GlobalPosition();
			knownVel = ((targetUnit.rb != null) ? targetUnit.rb.velocity : Vector3.zero);
			knownAccel = (knownVel - knownVelPrev) / Time.fixedDeltaTime;
			knownVelPrev = knownVel;
		}


		private void SendTargetInfo()
		{
			Vector3 platformVel = (missile.timeSinceSpawn < 3f) ? (missile.transform.forward * topSpeed) : missile.rb.velocity;
			Vector3 move = missile.IsArmed() ? TargetCalc.GetLeadVectorWithAccel(knownPos, missile.GlobalPosition(), knownVel, platformVel, knownAccel, maxLead) : Vector3.zero;
			GlobalPosition globalPosition = knownPos + move;
			globalPosition.y = Mathf.Max(globalPosition.y, 0f);
			missile.SetAimpoint(globalPosition, knownVel);
		}


		public override void Seek()
		{
			UpdateTarget();

			if (!missile.IsArmed() && missile.timeSinceSpawn > armDelay)
			{
				missile.Arm();
			}
			if (!guidance && missile.timeSinceSpawn > guidanceDelay)
			{
				guidance = true;
				GlobalPosition globalPosition;
				if (targetUnit != null && missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(targetUnit, out globalPosition))
				{
					knownPos = globalPosition;
				}
				return;
			}
			if (targetTransform != null && targetUnit != null)
			{
				jamAccumulation -= Mathf.Max(jamAccumulation, 0.2f) * Mathf.Max(jamTolerance, 0.1f) * Time.deltaTime;
				jamAccumulation = Mathf.Clamp01(jamAccumulation);
				if (GetTrackingStrength(targetUnit) >= radarParams.minSignal)
				{
					missile.SetTarget(targetUnit);
					timeWithoutTrack = 0f;
					LockedMode();
				}
				else
				{
					SearchMode();
				}

				lostTarget = false;
			}
			else
			{
				knownPos += knownVel * Time.fixedDeltaTime;
				if (targetUnit == null && missile.IsArmed())
				{
					lostTarget = true;
				}
			}
			SendTargetInfo();



			if (lostTarget)
				reaquireTime -= Time.fixedDeltaTime;
			else
				reaquireTime = targetReaquireTime;


			if (reaquireTime <= 0)
			{
				missile.Detonate(missile.rb.velocity, false, false);
			}
		}

	}
}

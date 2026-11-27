//This file is part of PREACT Copyright (C) 2025 Jonathan Wahlqvist
//WUIPlatform is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by
//the Free Software Foundation, either version 3 of the License, or (at your option) any later version.
//This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
//MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU General Public License for more details.
//You should have received a copy of the GNU General Public License along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System.Collections.Generic;
using System.Numerics;
using PREACT;
using PREACT.Evacuation;
using PREACT.Input;
using PREACT.Math;
using PREACT.Pedestrian;

namespace PREACT.Pedestrian
{
/// A unit of persons (could also be just one person) that travel together to reach their goal (car).
/// A response time and total travel time is pre-calculated when intialized and late rused to determine if they have reached that goal.
	public class MacroHousehold
	{
		public enum MovementState { Routine, PreEvacuation,	Defending, WalkingToAccessPoint, WaitingForPickup, EvacByVehicle, EvacByFoot, Evacuated	}

		public enum AwarenessState { Awake, Asleep, Distressed }

		private MovementState _movementState;
		private AwarenessState _awarenessState;
		private float _evacuationAwareTime;
		private float _startMovingTime;
		private float _reachAccessPointTime;
		private int _peopleInHousehold;
		private int _vehicleCount;
		private float _travelTime;
		private PopulationData.HouseholdData _houseHoldData;
		private Vector2d _homePosition;
		private Vector2d _vehiclePosition;
		private EvacuationGroup _evacuationGroup;
		private EvacuationBehavior _evacuationBehavior;
		private List<MacroHousehold> _neighbors;
		

		public int PeopleInHousehold => _peopleInHousehold;
		public MovementState CurrentMovementState => _movementState;
		public EvacuationGroup EvacuationGroup => _evacuationGroup;
		public Vector2d HomePosition => _homePosition;
		public AwarenessState CurrentAwarenessState => _awarenessState;
		public int VehicleCount { get => _vehicleCount; }
		

		/// <summary>
		/// Creates a household that will move as a unit.
		/// evacuation time is determined based in distance/walking speed and response time
		/// </summary>
		public MacroHousehold(PopulationData.HouseholdData householdData, float walkingSpeed, EvacuationGroup evacuationGroup, Simulation simulation)
		{
			PopulationInput popInput = simulation.Input.Population;
			MacroHouseholdSimInput houseInput = simulation.Input.PedestrianModule.MacroHouseholdSimInput;
			_evacuationGroup = evacuationGroup;
			_evacuationBehavior = evacuationGroup.GetProbableEvacuationBehavior();
			_houseHoldData = householdData;
			_peopleInHousehold = householdData.peopleCount;

			_vehicleCount = Mathd.Min(PeopleInHousehold, evacuationGroup.Demographics.VehicleDemographics.SampleVehicleCount(_peopleInHousehold));

			Vector2d temp = simulation.Spatial.GetSimulationPosition(householdData.originLatLon);
			_homePosition = new Vector2d(temp.x, temp.y);
			temp = simulation.Spatial.GetSimulationPosition(householdData.roadAccessLatLon);
			_vehiclePosition = new Vector2d(temp.x, temp.y);
			float walkingDistance = (float)Vector2d.Distance(_homePosition, _vehiclePosition) * houseInput.WalkingDistanceModifier;
			_travelTime = walkingDistance / walkingSpeed;
			_movementState = MovementState.Routine;
		}

		public void CollectNeighbors()
		{
			_neighbors = _evacuationGroup.GetNeighbors(this, 100.0);
		}

		public void Step(MacroHouseholdSim sim, double simulationTime, double deltaTime)
		{
			if (_movementState == MovementState.Routine)
			{
				if (CheckShadowEvacuation(deltaTime))
				{
					StartEvacuation(simulationTime);
					return; // we can't have two states within the step, so any state chnage should only apply next step
				}
				else
				{
					return;
				}
			}
			else if (_movementState == MovementState.Defending || _movementState > MovementState.WalkingToAccessPoint)
			{
				return;
			}

			if (_movementState == MovementState.PreEvacuation)
			{
				if (simulationTime >= _startMovingTime)
				{
					_movementState = MovementState.WalkingToAccessPoint;
				}
			}
			else if (_movementState == MovementState.WalkingToAccessPoint)
			{
				if(simulationTime >= _reachAccessPointTime)
				{
                    int usedVehicles;

                    if (_vehicleCount > 0)
                    {
                        _movementState = MovementState.EvacByVehicle;
						usedVehicles = 1;
                        if (_vehicleCount > 1 && _peopleInHousehold > 1)
						{
							usedVehicles = Random.valueD < _evacuationBehavior.UseMultipleVehiclesProbability ? 2 : 1;
                        }						
                    }
                    else
                    {
						usedVehicles = 0;
                        _movementState = MovementState.WaitingForPickup;
                    }

                    sim.ReachedAccessPoint(this, usedVehicles);
                }				
			}
		}

		double timeToUpdate = 30.0 + Random.valueD * 30.0;
		private bool CheckShadowEvacuation(double deltaTime)
		{
			timeToUpdate -= deltaTime;
			if(timeToUpdate > 0.0)
			{
				return false;
			}
			else
			{
                timeToUpdate = 30.0 + Random.valueD * 30.0;
            }

			bool triggerShadowEvacuation = false;
			int evacuatingNeighborsCount = 0;
			for (int i = 0; i < _neighbors.Count; i++)
			{
				if (_neighbors[i].CurrentMovementState > MovementState.Defending)
				{
					evacuatingNeighborsCount++;
                    if (evacuatingNeighborsCount >= 4)
                    {
                        triggerShadowEvacuation = true;
						break;
                    }
                }
			}
			
			return triggerShadowEvacuation;
		}

		public void ReceiveEvacuationOrder(double simulationTime, MacroHouseholdSim sim)
		{
			// if we actually receive the message to evacuate
			if (_movementState != MovementState.Routine || !_evacuationBehavior.GetAwareness(this))
			{
				//TODO: treat "worse" order/escalation
				return;
			}

			_evacuationAwareTime = (float)simulationTime;
			
			//do we do as we are told?
			if (_evacuationBehavior.GetCompliance(this))
			{
				StartEvacuation(simulationTime);
			}
			else
			{
				_movementState = MovementState.Defending;
				_reachAccessPointTime = float.MaxValue;
				_startMovingTime = float.MaxValue;
			}

			sim.HouseholdReacted(this);
		}

		private void StartEvacuation(double simulationTime)
		{
            float responseTime = _evacuationBehavior.GetProbableResponseTime(this);
            if (responseTime == float.MaxValue)
            {
                _startMovingTime = float.MaxValue;
                _reachAccessPointTime = float.MaxValue;                
            }
            else
            {
                _startMovingTime = (float)simulationTime + responseTime;
                _reachAccessPointTime = (float)simulationTime + responseTime + _travelTime;
            }

            //set our state
            if (responseTime == float.MaxValue)
            {
                _movementState = MovementState.Defending;
            }
            else if (responseTime == 0.0f)
            {
                _movementState = MovementState.WalkingToAccessPoint;
            }
            else
            {
                _movementState = MovementState.PreEvacuation;
            }
        }

		public Vector2d GetAccessPointLatLon()
		{
			return _houseHoldData.roadAccessLatLon;
		}

		//states are used in shader to apply color
		public Vector4 GetPositionAndState(double time)
		{
			float state = ((float)_movementState + 0.5f) * 0.125f;
			double ratio = Mathd.Clamp01((time - (double)_startMovingTime) / (double)(_reachAccessPointTime - _startMovingTime));
			if (_movementState == MovementState.Routine)
			{
				ratio = 0.0;
			}
			Vector2d position = Vector2d.Lerp(_homePosition, _vehiclePosition, ratio);
			return new Vector4((float)position.x, (float)position.y, PeopleInHousehold, state);
		}
	}
}
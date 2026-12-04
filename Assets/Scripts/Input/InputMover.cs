using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

public class InputMover : MonoBehaviour
{
    [SerializeField] float resetCyclePressedTime = 2.0f;
    [SerializeField] float resetBlackTime = 0.5f;
    [SerializeField] float resetFadeInTime = 0.8f;
    private CharacterMovement moveCharacter;
    private Camera camera;

    private Vector2 lastNonZeroMoveDir;

    // what holds the controls now (a fire run, a fall's stun); they come back when the last one lets go
    private readonly HashSet<object> blockers = new();
    private bool controlsEnabled => blockers.Count == 0;

    private float resetCycleTimer = 0.0f;
    private bool startResetTrigger = false;

    void Start()
    {
        moveCharacter = this.GetComponent<CharacterMovement>();
        camera = GameObject.Find("Main Camera").GetComponent<Camera>();
    }

    public void OnMove(InputValue value)
    {
        // var mDir = eventData.moveDir;
        // switch (mDir) {
        //     case MoveDirection.Left:
        //         moveDir.x = -1;
        //         break;
        //     case MoveDirection.Right:
        //         moveDir.x = 1;
        //         break;
        //     case MoveDirection.Down:
        //         moveDir.z = -1;
        //         break;
        //     case MoveDirection.Up:
        //         moveDir.z = 1;
        //         break;

        // }
        // Debug.Log($"---- Move {value.Get<Vector2>()}");
        var inputDir = value.Get<Vector2>();

        // var dir = new Vector2(moveCharacter.transform.forward.x, moveCharacter.transform.forward.z);

        // var dotdir = new Vector2(
        //     Vector2.Dot(camera.transform.forward, Vector3.forward),
        //     Vector2.Dot(camera.transform.right, Vector3.right)
        // );
        // var dir = new Vector2(
        //     camera.transform.forward.x,
        //     camera.transform.forward.z
        // );
        // dir.Normalize();
        Vector3 right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
        Vector3 forward = Vector3.Cross(right, Vector3.up);
        Vector3 world = forward * inputDir.y + right * inputDir.x;
        Vector2 moveVec = new Vector2(world.x, world.z);
       
        if (controlsEnabled)
        {
            moveCharacter.ApplyMoveDirection(moveVec);
        }
        if (Math.Abs(moveVec.x) > 0.0f || Math.Abs(moveVec.y) > 0.0f)
            {
                //  Debug.Log($"------ Sotred Last NonZero Move {new Vector2(lastNonZeroMoveDir.x, lastNonZeroMoveDir.y)}");   
                lastNonZeroMoveDir = moveVec;
            }
        

        //  Debug.Log($"----- Camera Forward {camera.transform.forward} forward {forward} right { right}");

    }

    public Vector2 GetLastNonZeroMoveDir()
    {
        return lastNonZeroMoveDir;
    }


    public void OnShift(InputValue value)
    {
        if (controlsEnabled)
        {
            moveCharacter.running = value.isPressed;
        }


    }

    public void OnResetCycle(InputValue value)
    {
        if (value.isPressed)
        {
            startResetTrigger = true;
        }
        else if (startResetTrigger)
        {
            StopReset(0f);
        }
    }

    private void StopReset(float blackTime)
    {
        resetCycleTimer = 0.0f;
        startResetTrigger = false;
        ScreenFade.To(0f, resetFadeInTime, blackTime);
    }


    public void EnableControls(bool enable, object by)
    {
        if (enable) blockers.Remove(by);
        else blockers.Add(by);
    }

    // Update is called once per frame
    void Update()
    {
        if (startResetTrigger)
        {
            resetCycleTimer += Time.deltaTime;
            ScreenFade.To(resetCycleTimer / resetCyclePressedTime, saving: true);
            if (resetCycleTimer >= resetCyclePressedTime)
            {
                NpcWorld.Instance.RequestReset();
                StopReset(resetBlackTime);
            }
        }
       
        
    }
}

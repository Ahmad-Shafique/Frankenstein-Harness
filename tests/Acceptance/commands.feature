Feature: Coordinator commands keep the active run consistent

  Scenario: Revise and reconnect to a CSV run
    Given a selected CSV project is waiting for planner repair
    When I revise the goal and replay the same command
    And I set the worker limit to 20
    And I switch the planner at its next turn
    And I reconnect using a fresh command client
    Then the same run has two goal revisions and one applied switch
    And offline usage, status, and help leave provider activity unchanged

  Scenario: Export a stopped run and inspect a portable handoff
    Given a selected CSV project is waiting for planner repair
    When I pause the stopped run
    And I export a handoff of the stopped run and stop the coordinator
    And I inspect the moved handoff from a fresh workspace
    Then a tampered copy reports damaged evidence

  Scenario: Export a completed run and inspect it offline
    Given a selected CSV project is waiting for planner repair
    When I revise the goal and replay the same command
    And I set the worker limit to 20
    And I switch the planner at its next turn
    Then I export the completed run and inspect it from a fresh workspace without authority over it

  Scenario: The doctor reports an unavailable engine while local pipes work
    Given a selected CSV project is waiting for planner repair
    When I ask the doctor to probe the workspace before planning
    And I see the pipe-backed probe ready while the engine is unavailable
    Then I cancel the probed run

  Scenario: Explain historical staffing and planning decisions after settings change
    Given a selected CSV project is waiting for planner repair
    When I set a delivery target, manual worker limit, and planning instructions
    And I change those settings and restart the coordinator
    Then /explain still cites the original decision inputs for the earlier turns

  Scenario: Compare two configured model routes on the pinned project worktree
    Given a selected CSV project is waiting for planner repair
    When I run /compare across two configured routes within a shared token cap
    Then the comparison report records separate trials, failure denominators, and unknown pricing

  Scenario: Stream and settle a local M4 thread across coordinator restart
    Given a clean local M4 coordinator is running
    When I create and send a local M4 turn
    And I poll its ordered streamed transcript
    And I settle the displayed local completion
    And I restart and reload the local M4 coordinator
    Then the same local M4 thread reloads as settled

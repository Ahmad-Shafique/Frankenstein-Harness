Feature: Coordinator commands keep the active run consistent

  Scenario: Revise and reconnect to a CSV run
    Given a selected CSV project is waiting for planner repair
    When I revise the goal and replay the same command
    And I set the worker limit to 20
    And I switch the planner at its next turn
    And I reconnect using a fresh command client
    Then the same run has two goal revisions and one applied switch
    And offline usage, status, and help leave provider activity unchanged

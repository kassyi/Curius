# Method: over-rejection

**Question**: what does the code refuse although it is correct, without evidence that it cannot be supported?

Tests that compare several implementations do not see this: they all refuse in the same way. Agents add a refusal when a case is hard, and its message then reads like a law of nature.

1. List the refusals of the area: diagnostics, exceptions for unsupported input, "not supported" rows in the documentation.
2. Put each into one class:

   | Class | Needs |
   | :- | :- |
   | A: impossible | A proof, or the document that leaves the result undefined, quoted |
   | B: decided | The rule, document or issue that records the decision. Say in a few words whether it is technically possible |
   | C: no evidence | A translation or an implementation that keeps the meaning, shown as code |
   | D: open | What has to be measured to decide |

3. Do not accept the stated reason. Ask what it assumes, and look for uses for which the assumption does not hold: a value that never leaves the method, a type known at compile time, a length that is a constant.
4. Look for a similar form that the project already supports. It often has the needed translation.
5. Split a refusal that covers several forms, and judge each form.
6. Read the condition that raises the refusal. It may also catch correct forms to which the reason does not apply.

**Try to refute every C**: order of evaluation, exceptions, aliasing, recursion, lifetime, concurrency and speed. Report the conditions that remain. A probe of a C is the original form, shown to be refused, next to the translated form, shown to give the result of the original where it does run.

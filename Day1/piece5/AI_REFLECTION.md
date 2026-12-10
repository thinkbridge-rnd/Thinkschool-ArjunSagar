# AI Reflection

What claude got right
Claude understood the existing code pretty well and suggested using the strategy pattern for coupon calculations. It separated the coupon logic into different classes without making things too complicated. I asked it to keep the database fallback in the service itself and not generate new tests since i wanted to use copilot for that.

Where i would catch claude's mistakes
I went through the diff and checked if the existing coupon behaviour was still the same, especially the SAVE20 condition, case sensitivity and database fallback. I didnt find any actual bugs but the existing tests were not enough to cover all the coupon rules.

Where copilot saved time
Copilot generated the basic structure of all three tests and reused the existing helper methods. This saved me some time as i didnt have to write everything from scratch.

Where copilot went wrong
In the first test, copilot checked the 400 error but missed checking if the order was saved or inventory was modified. I added those assertions myself.
In the second test, the subtotal was supposed to be exactly 200 but it was actually 27. The test would have passed without testing the actual boundry condition.
In the third test, copilot misunderstood the helper method parameters, used properties that didnt exist and calculated the discounts incorrectly. I checked the models and manually calculated the expected values. After correcting everything, all 7 tests passed.

Which tool at 2 AM IST
I would probably go with claude code first since it can go through multiple files and understand the overall flow better. For smaller fixes and writing tests i would prefer copilot. One thing i realised is that even if AI generated tests pass, it doesn't necessarily mean they are testing the right thing.
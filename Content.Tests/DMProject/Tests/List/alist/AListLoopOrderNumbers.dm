// A loop over an alist visits its number keys from lowest to highest, whatever order they were added in

/proc/RunTest()
	var/alist/AL = alist()
	AL[5] = "a"
	AL[1] = "b"
	AL[3] = "c"
	AL[-2] = "d"
	AL[2.5] = "e"
	AL[0] = "f"
	AL[100] = "g"
	AL[-7.25] = "h"
	AL[4] = "i"
	ASSERT(AL.Join(",") == "-7.25,-2,0,1,2.5,3,4,5,100")

	// The same goes for the keys given to alist()
	AL = alist(5 = "a", 1 = "b", 3 = "c", -4 = "d")
	ASSERT(AL.Join(",") == "-4,1,3,5")

	// A key that is removed and added again goes back to its place
	AL -= 3
	ASSERT(AL.Join(",") == "-4,1,5")
	AL[3] = "c again"
	ASSERT(AL.Join(",") == "-4,1,3,5")

	// Giving a key another value doesn't move it
	AL[5] = "another a"
	ASSERT(AL.Join(",") == "-4,1,3,5")

	// A copy is in the same order
	var/alist/copy = AL.Copy()
	ASSERT(copy.Join(",") == "-4,1,3,5")

	// So is an emptied list that is filled again
	AL.Cut()
	AL[3] = "a"
	AL[1] = "b"
	AL[2] = "c"
	ASSERT(AL.Join(",") == "1,2,3")

	// Infinity and very small numbers are in their place too
	var/infinity = 1e31 * 1e31
	var/list/numbers = list(3, infinity, -infinity, 1, 0, 16777216, 1e-40, -16777216, 0.1, -1e-40)
	AL = alist()
	for(var/number in numbers)
		AL[number] = TRUE
	ASSERT(AL.len == numbers.len)

	var/count = 0
	var/previous
	for(var/number in AL)
		count++
		if(count == 1)
			ASSERT(number == -infinity)
		else
			ASSERT(number > previous)
		previous = number
	ASSERT(count == numbers.len)
	ASSERT(previous == infinity)

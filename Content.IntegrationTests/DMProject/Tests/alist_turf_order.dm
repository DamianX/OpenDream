// A loop over an alist visits its turf keys along x, then y, then z, whatever order they were added in
/datum/unit_test/alist_turf_order/RunTest()
	var/list/turfs = block(1, 1, 1, world.maxx, world.maxy, world.maxz)
	ASSERT(turfs.len == world.maxx * world.maxy * world.maxz)

	// Added from last to first
	var/alist/by_turf = alist()
	for(var/i = turfs.len, i >= 1, i--)
		by_turf[turfs[i]] = i
	check_order(by_turf, turfs.len)

	// Added every other one, then the rest
	by_turf = alist()
	for(var/i = 2, i <= turfs.len, i += 2)
		by_turf[turfs[i]] = i
	for(var/i = 1, i <= turfs.len, i += 2)
		by_turf[turfs[i]] = i
	check_order(by_turf, turfs.len)

	// A turf that is removed and added again goes back to its place
	var/turf/removed = locate(2, 2, 1)
	by_turf -= removed
	by_turf[removed] = 0
	check_order(by_turf, turfs.len)

/datum/unit_test/alist_turf_order/proc/check_order(alist/by_turf, expected_count)
	var/count = 0
	for(var/turf/T in by_turf)
		count++
		ASSERT(count == T.x + (T.y - 1) * world.maxx + (T.z - 1) * world.maxx * world.maxy)
	ASSERT(count == expected_count)

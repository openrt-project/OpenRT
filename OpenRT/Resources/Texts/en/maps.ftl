# Where: sign-in card, under the heading, while one download waits for the sign-in
# Means: the download goes on by itself once the player has signed in
# Room: about 50 letters, one line
maps-download-after-signin = Sign in to start downloading this map.

# Where: sign-in card, under the heading, while several downloads wait for the sign-in
# Means: the same as maps-download-after-signin, with how many wait
# Room: about 55 letters, one line
# $count: how many downloads wait, such as 3
maps-downloads-after-signin = { $count ->
    [one] Sign in to start downloading { $count } selected map.
   *[other] Sign in to start downloading { $count } selected maps.
}

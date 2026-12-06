# Working on offload

- All build output goes in `build/` at the top of the project. No `bin` or `obj` folders under the projects.
- Test cards and trial archives, whether made by the automated tests or by hand, go in `build/test-cards/`
  and nowhere else on the disk. Keep them small (a few MB in total) and delete hand-made ones when done.
- Commit each change as it is made.

# Releasing

A release starts from a tag. GitHub Actions then tests, builds, creates the GitHub release and publishes to the
Visual Studio Marketplace.

## One-time setup

### 1. Create the Marketplace publisher

1. Sign in to the [publisher page](https://marketplace.visualstudio.com/manage/createpublisher) with a Microsoft account.
2. Create a publisher. Its **ID** is part of the public address and can't be changed later.

### 2. Allow this repository to publish

Publishing uses [trusted publishing](https://learn.microsoft.com/visualstudio/extensibility/walkthrough-publishing-a-visual-studio-extension-via-command-line):
GitHub proves its identity for each run, so there is no access token to store or renew.

On the publisher's page, add a trusted publishing policy for GitHub Actions with:

| Setting | Value |
| --- | --- |
| Repository | This repository's owner and name |
| Workflow | `release.yml` |
| Environment, if asked | `marketplace` |

### 3. Configure GitHub

In **Settings** of the repository:

1. **Environments:** create `marketplace`. Add yourself as a required reviewer to approve each publication.
2. **Secrets and variables > Actions > Variables:** add `VS_MARKETPLACE_PUBLISHER` with the publisher ID. Until it exists, releases go to GitHub only.
3. **Rules:** protect `main` and require the CI checks.
4. **Advanced Security:** turn on private vulnerability reporting, which `SECURITY.md` relies on.

## Each release

1. Set the version in all files:

   ```powershell
   ./eng/Version.ps1 -Set 0.2.0
   ```

2. In `CHANGELOG.md`, move the "Unreleased" lines under the new version and its date.
3. Check that `marketplace/overview.md` matches what the extension does.
4. Merge these changes to `main` through a pull request.
5. Tag the merged commit:

   ```powershell
   git switch main
   git pull
   git tag v0.2.0
   git push origin v0.2.0
   ```

6. Approve the `marketplace` step in the **Actions** tab.

The workflow stops if the tag and the version in the code differ.

## If something goes wrong

- **Publishing failed:** fix the setup, then use **Re-run failed jobs**. The GitHub release is kept.
- **The workflow itself needs a fix:** release a new version. A tag always runs the workflow it was created with.
- **A released version has a bug:** release a higher version. Visual Studio offers an update only when the number increases.

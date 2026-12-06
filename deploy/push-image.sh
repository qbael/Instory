#!/usr/bin/env bash
# A workflow retry reuses the immutable image for the same commit.
set -euo pipefail
: "${ECR_REGISTRY:?}" "${ECR_REPOSITORY:?}" "${RELEASE_SHA:?}"
status=$(aws ecr batch-get-image --repository-name "$ECR_REPOSITORY" \
    --image-ids "imageTag=$RELEASE_SHA" \
    --query 'failures[0].failureCode' --output text)
case "$status" in
    None) echo "Reusing image for $RELEASE_SHA"; exit 0 ;;
    ImageNotFound) ;;
    *) echo "Cannot check ECR image for $RELEASE_SHA: $status" >&2; exit 1 ;;
esac
image="$ECR_REGISTRY/$ECR_REPOSITORY:$RELEASE_SHA"
docker build -t "$image" ./backend
docker push "$image"

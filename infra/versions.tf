terraform {
  required_version = ">= 1.9"

  required_providers {
    docker = {
      source  = "kreuzwerker/docker"
      version = "~> 4.7"
    }
  }
}

# Uses the Docker engine on this machine. Nothing is created anywhere else.
provider "docker" {}

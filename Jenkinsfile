pipeline {
    agent any

    parameters {
        booleanParam(
            name: 'DEPLOY_TO_K8S',
            defaultValue: false,
            description: 'Enable this to deploy the newly built images to the Fundoo Kubernetes cluster.'
        )
    }
    options {
        timestamps()
        disableConcurrentBuilds()
        timeout(time: 40, unit: 'MINUTES')
    }

    environment {
        DOCKERHUB_NAMESPACE = 'vishvas18'
        DOCKERHUB_CREDENTIALS = 'dockerhub-vishvas18'
        KUBECONFIG = '/var/lib/jenkins/.kube/config'
        K8S_NAMESPACE = 'fundoo'
    }

    stages {

        stage('Checkout') {
            steps {
                checkout scm

                script {
                    env.IMAGE_TAG = sh(
                        script: 'git rev-parse --short=12 HEAD',
                        returnStdout: true
                    ).trim()

                    echo "Building commit: ${env.IMAGE_TAG}"
                }
            }
        }

        stage('Build Docker Images') {
            steps {
                sh '''
                    set -eu

                    docker build \
                      -f Dockerfile \
                      -t ${DOCKERHUB_NAMESPACE}/fundoo-user-api:${IMAGE_TAG} .

                    docker build \
                      -f src/Services/Notification/Fundoo.Notification.Api/Dockerfile \
                      -t ${DOCKERHUB_NAMESPACE}/fundoo-notification-api:${IMAGE_TAG} .

                    docker build \
                      -f src/ApiGateway/Fundoo.ApiGateway/Dockerfile \
                      -t ${DOCKERHUB_NAMESPACE}/fundoo-gateway-api:${IMAGE_TAG} .

                    docker build \
                      -f src/Services/Notes/Fundoo.Notes.Api/Dockerfile \
                      -t ${DOCKERHUB_NAMESPACE}/fundoo-notes-api:${IMAGE_TAG} .
                '''
            }
        }

        stage('Push Images to Docker Hub') {
            steps {
                withCredentials([
                    usernamePassword(
                        credentialsId: "${DOCKERHUB_CREDENTIALS}",
                        usernameVariable: 'DH_USER',
                        passwordVariable: 'DH_TOKEN'
                    )
                ]) {
                    sh '''
                        set -eu
                        trap 'docker logout || true' EXIT

                        echo "$DH_TOKEN" | docker login \
                          --username "$DH_USER" \
                          --password-stdin

                        docker push ${DOCKERHUB_NAMESPACE}/fundoo-user-api:${IMAGE_TAG}
                        docker push ${DOCKERHUB_NAMESPACE}/fundoo-notification-api:${IMAGE_TAG}
                        docker push ${DOCKERHUB_NAMESPACE}/fundoo-gateway-api:${IMAGE_TAG}
                        docker push ${DOCKERHUB_NAMESPACE}/fundoo-notes-api:${IMAGE_TAG}
                    '''
                }
            }
        }

	stage('Kubernetes Preflight') {
           when {
               expression {
                   params.DEPLOY_TO_K8S
                }
          }
          steps {
                sh '''
                    set -eu

                    echo "Checking Kubernetes identity..."
                    kubectl auth whoami

                    for deployment in gateway user notes notification; do
                        echo "Checking deployment: $deployment"

                        kubectl get deployment "$deployment" \
                          -n "$K8S_NAMESPACE"

                        test "$(kubectl auth can-i patch "deployment/$deployment" \
                          -n "$K8S_NAMESPACE")" = "yes"

                        test "$(kubectl auth can-i get "deployment/$deployment" \
                          -n "$K8S_NAMESPACE")" = "yes"

                        test "$(kubectl auth can-i watch "deployment/$deployment" \
                          -n "$K8S_NAMESPACE")" = "yes"
                    done
                '''
            }
        }

         stage('Deploy to Kubernetes') {
             when {
                 expression {
                     params.DEPLOY_TO_K8S
                  }
             }
             steps {
                sh '''
                    set -eu

                    kubectl set image deployment/gateway \
                      gateway=${DOCKERHUB_NAMESPACE}/fundoo-gateway-api:${IMAGE_TAG} \
                      -n "$K8S_NAMESPACE"

                    kubectl set image deployment/user \
                      user=${DOCKERHUB_NAMESPACE}/fundoo-user-api:${IMAGE_TAG} \
                      -n "$K8S_NAMESPACE"

                    kubectl set image deployment/notes \
                      notes=${DOCKERHUB_NAMESPACE}/fundoo-notes-api:${IMAGE_TAG} \
                      -n "$K8S_NAMESPACE"

                    kubectl set image deployment/notification \
                      notification=${DOCKERHUB_NAMESPACE}/fundoo-notification-api:${IMAGE_TAG} \
                      -n "$K8S_NAMESPACE"
                '''
            }
        }

          stage('Verify Kubernetes Rollouts') {
             when {
                 expression {
                      params.DEPLOY_TO_K8S
                  }
             }
             steps {
                sh '''
                    set -eu

                    kubectl rollout status deployment/gateway \
                      -n "$K8S_NAMESPACE" --timeout=180s

                    kubectl rollout status deployment/user \
                      -n "$K8S_NAMESPACE" --timeout=180s

                    kubectl rollout status deployment/notes \
                      -n "$K8S_NAMESPACE" --timeout=180s

                    kubectl rollout status deployment/notification \
                      -n "$K8S_NAMESPACE" --timeout=180s

                    echo "All application deployments rolled out successfully."
                '''
            }
        }
    }

    post {
        success {
            echo "CI/CD completed successfully. Image tag: ${env.IMAGE_TAG}"
        }

        failure {
            echo "CI/CD failed. Inspect the failed stage before retrying."
        }

        always {
            echo "Pipeline execution finished."
        }
    }
}
